using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-30 city-econ patch tests:
/// - SR29r2-A2 BF#1: move_army partial-move receipt surfaces FoW-safe visible destination blockers
///   (e.g. CanCrossCity=False, foreign district, impassable terrain) without leaking ExploredFogged tiles.
/// - Tracked credential-free ManualAll profile highcap_700k_dual_1214_qwen4_manualall.json.
/// </summary>
public static class SR30CityEconPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR30-CEP-1: SR29r2-A2 BF#1 move_army partial-move surfaces LiveVisible destination blockers without fog leaks", () =>
        {
            const int W = 80;
            const int H = 40;
            int originTile = 23 * W + 63;
            int stoppedTile = 23 * W + 64;
            int destTile = 24 * W + 65;

            static EmpireCompleteHumanView MoveView(int frame, int armyTile, int col, int row, float mpRatio, string destVis, bool stoppable = true) => new()
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "sr30-g", LoadId = "sr30-l", EmpireIndex = 0, Turn = 74, SandboxFrame = frame,
                    WorldWidth = W, WorldHeight = H, WorldWrap = true, IsAlive = true, NumberOfMajorEmpires = 4,
                    BridgeVersion = ArenaRelease.Current
                },
                UnavailableSections = new List<string>(),
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredTerritories = new List<TerritoryCompleteState>
                    {
                        new() { TerritoryIndex = 12, OwnerEmpireIndex = 1, SettlementStatus = "City" }
                    },
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new() { TileIndex = armyTile, Column = col, Row = row, TerritoryIndex = 12, VisibilityState = "LiveVisible", NodeFlags = "Stoppable" },
                        new()
                        {
                            TileIndex = 24 * W + 65, Column = 65, Row = 24, TerritoryIndex = 12, VisibilityState = destVis,
                            DistrictName = "Extension_Base_Money", NodeFlags = stoppable ? "Stoppable" : string.Empty
                        }
                    }
                },
                Diplomacy = new DiplomacyCompleteState
                {
                    MajorRelations = new List<MajorDiplomaticRelationDto>
                    {
                        new()
                        {
                            OtherEmpireIndex = 1,
                            ViewerAccess = new EmbassyAccessDto
                            {
                                ViewerEmpireIndex = 0, PartnerEmpireIndex = 1,
                                CanCrossTerritory = true, CanCrossCity = false
                            }
                        }
                    }
                },
                Military = new MilitaryCompleteState
                {
                    OwnArmies = new List<ArmyCompleteState>
                    {
                        new()
                        {
                            ArmyGuid = 2200UL, OwnerEmpireIndex = 0, TileIndex = armyTile, Column = col, Row = row,
                            TerritoryIndex = 12, MovementSpeed = 4f, GoToDestinationTileIndex = -1,
                            Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL, MovementRatio = mpRatio } }
                        }
                    }
                }
            };

            var cmd = new GameActionCommandDto
            {
                ActionId = "mv1",
                ActionType = "move_army",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "2200", ["tileIndex"] = destTile.ToString() }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "mv1", ActionType = "move_army", OrderType = "OrderGoTo",
                Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
            };

            var before = MoveView(100, originTile, 63, 23, 1.0f, "LiveVisible");
            var afterVisible = MoveView(102, stoppedTile, 64, 23, 0.25f, "LiveVisible");
            var visRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, afterVisible);
            Assert(visRes.Outcome == OrderOutcomeKind.Applied &&
                   visRes.Feedback.Contains("stopped short of `(65,24)`", StringComparison.Ordinal) &&
                   visRes.Feedback.Contains("see visible destination observations below", StringComparison.Ordinal) &&
                   visRes.Feedback.Contains("CanCrossCity=False", StringComparison.Ordinal) &&
                   visRes.Feedback.Contains("Extension_Base_Money", StringComparison.Ordinal) &&
                   !visRes.Feedback.Contains("interruption cause unconfirmed", StringComparison.Ordinal),
                $"Expected visible destination blocker on partial move:\n{visRes.Feedback}");

            // FoW negative control: ExploredFogged destination must NOT leak district or CanCrossCity.
            var afterFog = MoveView(102, stoppedTile, 64, 23, 0.25f, "ExploredFogged");
            var fogRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, afterFog);
            Assert(fogRes.Outcome == OrderOutcomeKind.Applied &&
                   fogRes.Feedback.Contains("interruption cause unconfirmed", StringComparison.Ordinal) &&
                   !fogRes.Feedback.Contains("CanCrossCity", StringComparison.Ordinal) &&
                   !fogRes.Feedback.Contains("Extension_Base_Money", StringComparison.Ordinal),
                $"Fogged destination leaked hidden info:\n{fogRes.Feedback}");
        });

        run("SR30-CEP-2: highcap_700k_dual_1214_qwen4_manualall.json is credential-free, ManualAll, and binds 0,2=1214 & 1,3=qwen4-max", () =>
        {
            string path = Path.Combine(FindRepoRoot(), "docs/sr12_scenarios/profiles/highcap_700k_dual_1214_qwen4_manualall.json");
            string raw = File.ReadAllText(path);
            Assert(!raw.Contains("ApiKey", StringComparison.OrdinalIgnoreCase) &&
                   !Regex.IsMatch(raw, "sk-" + "st-|Bearer\\s+[A-Za-z0-9._-]{16,}", RegexOptions.CultureInvariant),
                "Tracked profile must contain zero credentials.");
            using var doc = JsonDocument.Parse(raw);
            var r = doc.RootElement;
            Assert(r.GetProperty("RequireManualBattles").GetBoolean() &&
                   r.GetProperty("AllowTacticalContinuationAtLimit").GetBoolean() &&
                   r.GetProperty("ContextBudget").GetProperty("ContextWindowTokens").GetInt32() == 1000000 &&
                   r.GetProperty("ContextBudget").GetProperty("TargetContextUtilizationRatio").GetDouble() == 0.7 &&
                   r.GetProperty("ContextBudget").GetProperty("UseDynamicProfileBudget").GetBoolean(),
                "Profile missing ManualAll or 1M/0.70 dynamic budget settings.");
            var ov = r.GetProperty("EmpireModelOverrides");
            foreach (string s in new[] { "0", "2" })
            {
                var p = ov.GetProperty(s);
                Assert(p.GetProperty("Model").GetString() == "deepseek-v4.1-flash-1214" &&
                       p.GetProperty("ReasoningEffort").GetString() == "max" &&
                       p.GetProperty("MaxOutputTokens").GetInt32() == 393216 &&
                       p.GetProperty("RequestTimeoutSeconds").GetInt32() == 300 &&
                       p.GetProperty("MaxRetries").GetInt32() == 6 &&
                       !p.GetProperty("Stream").GetBoolean() &&
                       !p.GetProperty("ParallelToolCalls").GetBoolean() &&
                       p.GetProperty("RequireServedModelMatch").GetBoolean(),
                    $"Seat {s} 1214 config mismatch.");
            }
            foreach (string s in new[] { "1", "3" })
            {
                var p = ov.GetProperty(s);
                Assert(p.GetProperty("Model").GetString() == "qwen4-max" &&
                       p.GetProperty("ReasoningEffort").GetString() == "xhigh" &&
                       p.GetProperty("MaxOutputTokens").GetInt32() == 262144 &&
                       p.GetProperty("ThinkingBudget").GetInt32() == 262144 &&
                       p.GetProperty("RequestTimeoutSeconds").GetInt32() == 300 &&
                       p.GetProperty("MaxRetries").GetInt32() == 6 &&
                       !p.GetProperty("Stream").GetBoolean() &&
                       !p.GetProperty("ParallelToolCalls").GetBoolean() &&
                       p.GetProperty("RequireServedModelMatch").GetBoolean(),
                    $"Seat {s} qwen4-max config mismatch.");
            }
        });

        run("SR30-CEP-3: modified/created SR-30 city-econ files satisfy EOL, BOM, line caps, braces, and purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int Cap)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Simulation/StateDiffVerifier.cs", 980),
                ("docs/sr12_scenarios/profiles/highcap_700k_dual_1214_qwen4_manualall.json", 120),
                ("src/HumankindArena.Orchestrator/Tests/SR30CityEconPatchTests.cs", 220)
            };
            foreach (var (rel, cap) in targets)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r'), $"{rel} must remain pure LF.");
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= cap, $"{rel} exceeded line cap: {lines}/{cap}.");
                if (rel.EndsWith(".cs", StringComparison.Ordinal))
                {
                    string code = StripCommentsAndStrings(raw);
                    Assert(code.Count(c => c == '{') == code.Count(c => c == '}'), $"{rel} has unbalanced braces.");
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), $"{rel} has ?? 0.");
                    Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant), $"{rel} has empty catch.");
                }
            }
        });
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(source, @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SR30CityEconPatchTests assertion failed: " + message);
    }
}
