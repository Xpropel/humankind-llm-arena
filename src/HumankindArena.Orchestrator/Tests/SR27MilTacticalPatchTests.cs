using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-27 tactical patch verification suite:
/// - SR27-MT-1 (#1062 / SR26-B FB#3): Adjacent LiveVisible 0-step route failure surfaces native
///   PathResultStatus without weakening A-P0-2 multi-hex 0-step Fail oracle closure; PathFailureDetail
///   adds honest non-leaking district wall note without fabricating IsFortified/impassable.
/// - SR27-MT-2 (SR26-B FB#2): MilitaryRosterDetail keeps raw CannotTargetLand:EveryUnit while clarifying
///   it does NOT prevent fighting land armies (and omits the note when absent).
/// - SR27-MT-3 (SR26-B FB#6): LiveFormationPanel (actions:army) and FormatArmyActionsPanel (army_actions)
///   honestly disclose standalone Siege NotImplemented vs per-unit Siege Ready.
/// - SR27-MT-4: Pure LF, zero BOM, line caps, zero secrets, and zero python artifacts check.
/// </summary>
public static class SR27MilTacticalPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR27-MT-1 (#1062 / FB#3): Adjacent 0-step route failure keeps A-P0-2 intact and PathFailureDetail adds neutral district note", () =>
        {
            string root = FindRepoRoot();
            string routeSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "MilitaryAndCombatOrdersRoutePreview.cs"));
            Assert(routeSrc.Contains("sourceTile != targetTile && q.AStarResults.StepCount == 0", StringComparison.Ordinal) &&
                   routeSrc.Contains("DirectAdjacentFailureVisible(", StringComparison.Ordinal) &&
                   routeSrc.Contains("WorldPosition.GetTileIndexDistance(origin, target) != 1", StringComparison.Ordinal) &&
                   routeSrc.Contains("RouteDisclosure.UnconfirmedPath(directAdjFail,", StringComparison.Ordinal) &&
                   HumankindArena.PlayerScope.RouteDisclosure.UnconfirmedPath(true,
                       new RouteOptions {MaxTurns=1,AcceptDirectTransition=true},"Fail")
                       .Contains("Direct adjacent step failed with native PathResultStatus=", StringComparison.Ordinal),
                "Expected MilitaryAndCombatOrdersRoutePreview.cs to preserve A-P0-2 VisiblePathNow and report dist==1 LiveVisible failures honestly.");

            var view = MakeView(seat: 2, turn: 147, width: 80, height: 40);
            int ownTile = 20 * 80 + 24;
            int distTile = 21 * 80 + 24;
            int fogTile = 22 * 80 + 24;
            view.Map.HexTilesIncluded = true;
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = ownTile, Column = 24, Row = 20, VisibilityState = "LiveVisible" });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = distTile, Column = 24, Row = 21, VisibilityState = "LiveVisible", DistrictName = "Extension_Base_Luxury" });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = fogTile, Column = 24, Row = 22, VisibilityState = "ExploredFogged", DistrictName = "Extension_Base_Luxury" });
            view.Military.OwnArmies.Add(MakeArmy(owner: 2, armyGuid: 7783UL, tile: ownTile, col: 24, row: 20));

            var cmd = new GameActionCommandDto
            {
                ActionId = "sr27-adj", ActionType = "move_army",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "7783", ["tileIndex"] = distTile.ToString(), ["maxTurns"] = "1" }
            };
            var res = new GameActionResultDto
            {
                ActionId = "sr27-adj", ActionType = "move_army", Succeeded = false, IsTimeout = false,
                OutcomeKind = OrderOutcomeKind.Failed, OrderResponse = "PlayerPathUnavailable", PathResultStatus = "Fail"
            };
            string detail = SimulationOrderToolHandler.PathFailureDetail(cmd, res, view);
            Assert(detail.Contains("visible district: Extension_Base_Luxury", StringComparison.Ordinal) &&
                   detail.Contains("district wall/fortification state not exposed here", StringComparison.Ordinal) &&
                   detail.Contains("unconfirmed", StringComparison.Ordinal) &&
                   !detail.Contains("IsFortified=True", StringComparison.Ordinal) &&
                   !detail.Contains("impassable", StringComparison.Ordinal),
                $"Unexpected LiveVisible district path failure note:\n{detail}");

            var fogCmd = new GameActionCommandDto
            {
                ActionId = "sr27-fog", ActionType = "move_army",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "7783", ["tileIndex"] = fogTile.ToString(), ["maxTurns"] = "1" }
            };
            var fogRes = new GameActionResultDto
            {
                ActionId = "sr27-fog", ActionType = "move_army", Succeeded = false, IsTimeout = false,
                OutcomeKind = OrderOutcomeKind.Failed, OrderResponse = "PlayerPathUnavailable", PathResultStatus = null
            };
            string fogDetail = SimulationOrderToolHandler.PathFailureDetail(fogCmd, fogRes, view);
            Assert(fogDetail.Contains("OutsideLiveSight", StringComparison.Ordinal) &&
                   !fogDetail.Contains("Extension_Base_Luxury", StringComparison.Ordinal) &&
                   !fogDetail.Contains("wall/fortification", StringComparison.Ordinal),
                $"Fogged tile must never leak district note:\n{fogDetail}");
        });

        run("SR27-MT-2 (FB#2): MilitaryRosterDetail keeps CannotTargetLand:EveryUnit and clarifies it does not block land combat", () =>
        {
            var view = MakeView(seat: 1, turn: 358, width: 100, height: 50);
            var armyWithTag = MakeArmy(owner: 1, armyGuid: 5993UL, tile: 30 * 100 + 20, col: 20, row: 30);
            armyWithTag.AvailableUnitTags = new List<string> { "CannotTargetLand:EveryUnit" };
            var armyWithoutTag = MakeArmy(owner: 1, armyGuid: 6001UL, tile: 30 * 100 + 21, col: 21, row: 30);
            armyWithoutTag.AvailableUnitTags = new List<string> { "CanBreach:EveryUnit" };
            view.Military.OwnArmies.Add(armyWithTag);
            view.Military.OwnArmies.Add(armyWithoutTag);

            string withNote = EnginePanelInspector.InspectPanel(view, "military", "5993");
            Assert(withNote.Contains("CannotTargetLand:EveryUnit", StringComparison.Ordinal) &&
                   withNote.Contains("does NOT prevent fighting land armies", StringComparison.Ordinal),
                $"Expected CannotTargetLand clarification in roster:\n{withNote}");

            string withoutNote = EnginePanelInspector.InspectPanel(view, "military", "6001");
            Assert(withoutNote.Contains("CanBreach:EveryUnit", StringComparison.Ordinal) &&
                   !withoutNote.Contains("does NOT prevent fighting land armies", StringComparison.Ordinal),
                $"Army without CannotTargetLand must not emit note:\n{withoutNote}");
        });

        run("SR27-MT-3 (FB#6): actions:army and army_actions disclose Siege NotImplemented vs per-unit Siege Ready", () =>
        {
            var view = MakeView(seat: 1, turn: 359, width: 100, height: 50);
            view.Military.OwnArmies.Add(MakeArmy(owner: 1, armyGuid: 45220UL, tile: 30 * 100 + 22, col: 22, row: 30));

            var menu = LiveFormationPanel.ReadAsync(view, 1, 359, "actions:army:45220", null,
                (q, _) => Task.FromResult<FormationMenu?>(new FormationMenu
                {
                    Selection = q, Frame = 920,
                    Buttons = new List<FormationButton>
                    {
                        new FormationButton
                        {
                            Name = "Siege", ActionValue = 1, Ready = false,
                            OwnRestrictions = new[] { "NotImplemented" },
                            FailureFlags = new List<EngineFlags> { new EngineFlags { EnumType = "ArmyActionFailureFlags", MaskHex = "0x1", Names = new[] { "NotImplemented" } } }
                        }
                    }
                }), CancellationToken.None).GetAwaiter().GetResult();
            Assert(menu.Succeeded &&
                   menu.Feedback.Contains("standalone ArmyActionType.Siege", StringComparison.Ordinal) &&
                   menu.Feedback.Contains("no separate start-siege bridge order", StringComparison.Ordinal),
                $"Expected Siege NotImplemented clarification in LiveFormationPanel:\n{menu.Feedback}");

            var siegeUnitsResp = new ArmyUnitsActionResponseDto
            {
                Selection = new ArmyUnitsActionRequestDto { Viewer = 1, Turn = 359, ArmyGuid = 45220UL },
                SandboxFrame = 920, Succeeded = true, RequestStatus = "Ok", ArmyGuid = 45220UL,
                Units = new List<ArmyUnitActionsRowDto>
                {
                    new ArmyUnitActionsRowDto
                    {
                        UnitGuid = 9101UL, DefinitionName = "LandUnit_Era6_Common_AntiAirGuns",
                        Actions = new List<ArmyUnitActionEntryDto> { new ArmyUnitActionEntryDto { ActionName = "Siege", ActionValue = 1, IsValid = true } }
                    }
                }
            };
            string siegeUnitsPanel = EnginePanelInspector.FormatArmyActionsPanel(view, siegeUnitsResp);
            Assert(siegeUnitsPanel.Contains("per-unit `Siege` Ready reflects `RequestArmyUnitsAction` only", StringComparison.Ordinal) &&
                   siegeUnitsPanel.Contains("no standalone start-siege bridge order", StringComparison.Ordinal),
                $"Expected Siege Ready clarification in FormatArmyActionsPanel:\n{siegeUnitsPanel}");

            siegeUnitsResp.Units[0].Actions[0].ActionName = "AttackArmy";
            string nonSiegePanel = EnginePanelInspector.FormatArmyActionsPanel(view, siegeUnitsResp);
            Assert(!nonSiegePanel.Contains("per-unit `Siege` Ready", StringComparison.Ordinal),
                $"Non-Siege action profile must not emit Siege Ready note:\n{nonSiegePanel}");
        });

        run("SR27-MT-4: Patch file hygiene (pure LF, zero BOM, line caps, zero secrets, zero python files)", () =>
        {
            string root = FindRepoRoot();
            foreach (var (rel, cap) in new[]
                     {
                         ("src/HumankindLLMBridge/Orders/MilitaryAndCombatOrdersRoutePreview.cs", 980),
                         ("src/HumankindArena.Orchestrator/Tools/Simulation/PathFailureDetail.cs", 1000),
                         ("src/HumankindArena.CliHost/Panels/MilitaryRosterDetail.cs", 980),
                         ("src/HumankindArena.Orchestrator/Tools/LiveFormationPanel.cs", 300),
                         ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.ArmyActions.cs", 970),
                         ("src/HumankindArena.Orchestrator/Tests/SR27MilTacticalPatchTests.cs", 250)
                     })
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(bytes.Length > 0, $"Empty file: {rel}");
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"BOM in {rel}");
                string text = Encoding.UTF8.GetString(bytes);
                Assert(!text.Contains('\r'), $"CR byte in {rel}");
                Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), $"Secret prefix in {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines}L > cap {cap}L");
            }
            string[] pyHits = Directory.GetFiles(root, "*.*", SearchOption.AllDirectories)
                .Where(p => p.EndsWith(".py", StringComparison.OrdinalIgnoreCase) ||
                            p.EndsWith(".pyc", StringComparison.OrdinalIgnoreCase) ||
                            p.EndsWith(".pyo", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            Assert(pyHits.Length == 0, $"Forbidden Python artifacts present: {string.Join(", ", pyHits.Take(5))}");
        });
    }

    private static EmpireCompleteHumanView MakeView(int seat, int turn, int width, int height) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, Turn = turn, SandboxFrame = 920, IsAlive = true,
            WorldWidth = width, WorldHeight = height, GameId = "sr27-g", LoadId = "sr27-l",
            BridgeVersion = ArenaRelease.Current
        },
        Map = new MapVisionState(),
        Military = new MilitaryCompleteState()
    };

    private static ArmyCompleteState MakeArmy(int owner, ulong armyGuid, int tile, int col, int row) => new()
    {
        ArmyGuid = armyGuid, OwnerEmpireIndex = owner, TileIndex = tile, Column = col, Row = row,
        IsLocked = false, MovementSpeed = 4f,
        Units = new List<UnitCompleteState> { new UnitCompleteState { UnitGuid = armyGuid + 1000UL, DefinitionName = "Unit_Test", HealthRatio = 1f, MovementRatio = 1f } }
    };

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
