using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-08 Military &amp; Tactical Combat tests:
/// - OrderCreateBattle bare Invalid diagnostics via SR06 IL section 3 (FillAttackArmyFailures / FillAttackSettlementFailures
///   + adjacency check), preserving strict FoW gating and SeatDiagnostic17 forbidden-symbol isolation.
/// - SR06-P2-2 / SR10 IL section 5: FormatBattlePreviewFailure explains CheckBattleCombinations silent IsValid=false
///   while preserving pinned tokens, and PreviewRefusalContext surfaces strictly viewer-visible refusal causes.
/// </summary>
public static class SR08MilTacticalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR08-1: SandboxOrderDiagnostics.Field enriches bare OrderCreateBattle Invalid via SR06 FillAttack* helpers with strict FoW guards", () =>
        {
            string root = FindRepoRoot();
            string field = ReadRepo(root, "src/HumankindLLMBridge/SandboxOrderDiagnostics.Field.cs");
            string stripped = StripCommentsAndStrings(field);

            Assert(field.Contains("ReadCreateBattleFailures(rows, seat, x, stillCurrent);", StringComparison.Ordinal) &&
                   field.Contains("\"ArmyActionHelper.FillAttackArmyFailures\"", StringComparison.Ordinal) &&
                   field.Contains("\"ArmyActionHelper.FillAttackArmyFailures(tile)\"", StringComparison.Ordinal) &&
                   field.Contains("\"ArmyActionHelper.FillAttackSettlementFailures\"", StringComparison.Ordinal) &&
                   field.Contains("\"ArmyActionHelper.FillAttackSettlementFailures(tile)\"", StringComparison.Ordinal) &&
                   field.Contains("\"DepartmentOfBattles.ValidateBattleCreation.Adjacency\"", StringComparison.Ordinal) &&
                   field.Contains("TryInvokeSync(helper, null, args, out object acceptedObj)", StringComparison.Ordinal) &&
                   field.Contains("if (center.HasValue && stillCurrent() && Visible(seat, attackTile))", StringComparison.Ordinal) &&
                   field.Contains("ReferenceEquals(args[returnedArmyArgIndex.Value], expectedRaw)", StringComparison.Ordinal) &&
                   field.Contains("OrderExecutor.PlayerFlags(flags)", StringComparison.Ordinal) &&
                   field.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.Field.cs must wire SR06 FillAttack* + adjacency diagnostics via TryInvokeSync with strict FoW/identity guards.");

            foreach (string unsafeRead in new[]
            {
                "PostAndTrackOrder", "PostAndWaitOrder", "PostAndTrackRequest",
                "ValidateOrderFlyTo_ValidateDestination", "_TargetsPart",
                "GetStealingTradeTargetFailureFlags", "GetInfiltrableDistrictAt",
                "BombardmentHelper", "OtherEmbassy", "EngineFailureFlags.Clear"
            })
            {
                Assert(!stripped.Contains(unsafeRead, StringComparison.Ordinal),
                    $"SandboxOrderDiagnostics.Field.cs must not reference unsafe symbol '{unsafeRead}'.");
            }
        });

        run("SR08-2 (SR06-P2-2 / SR10): FormatBattlePreviewFailure explains CheckBattleCombinations silent refusal while preserving pins", () =>
        {
            var preview = new BattlePreviewDto
            {
                ViewerEmpireIndex = 1, AttackerEmpireIndex = 1, AttackerArmyGuid = 101UL, AttackerTileIndex = 0,
                Turn = 357, GameId = "sr08-g", LoadId = "sr08-l", ResultFrame = 550,
                DefenderGuid = 202UL, DefenderKind = "Army", DefenderEmpireIndex = 2, BattleTileIndex = 1,
                Succeeded = true, IsValid = false, EngineValid = false, IsFinished = false,
                RequestStatus = "Completed", PathResultStatus = "Success", UnavailableReason = "InvalidTarget"
            };
            var (code, text) = InspectionAndMetaToolHandler.FormatBattlePreviewFailure(preview);
            Assert(code == "BattlePreviewUnavailable" &&
                   text.Contains("IsValid=false", StringComparison.Ordinal) &&
                   text.Contains("IsFinished=false", StringComparison.Ordinal) &&
                   text.Contains("no rejection reason", StringComparison.Ordinal) &&
                   text.Contains("ProcessBattlePreviewRequest", StringComparison.Ordinal) &&
                   text.Contains("CheckBattleCombinations", StringComparison.Ordinal) &&
                   text.Contains("PathResultStatus=Success", StringComparison.Ordinal) &&
                   !text.Contains("InvalidTarget", StringComparison.Ordinal) &&
                   !text.Contains("ArmyLockedByBattle", StringComparison.Ordinal),
                $"Unexpected FormatBattlePreviewFailure output:\n{text}");
        });

        run("SR08-3 (SR06-P2-2): PreviewRefusalContext surfaces only viewer-visible refusal causes and fails closed on fogged targets", () =>
        {
            EmpireCompleteHumanView MakeView(bool originWater, bool targetWater, string targetDistrict, string targetVis,
                bool includeTargetArmy, string? diploState = null, string agreements = "")
            {
                var v = new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        EmpireIndex = 1, Turn = 357, SandboxFrame = 550,
                        GameId = "sr08-g", LoadId = "sr08-l",
                        BridgeVersion = ArenaRelease.Current,
                        WorldWidth = 10, WorldHeight = 10, NumberOfMajorEmpires = 4, IsAlive = true
                    },
                    UnavailableSections = new List<string>()
                };
                v.Map.HexTilesIncluded = true;
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState
                {
                    TileIndex = 0, Column = 0, Row = 0, VisibilityState = "LiveVisible", IsWater = originWater
                });
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState
                {
                    TileIndex = 2, Column = 2, Row = 0, VisibilityState = targetVis,
                    IsWater = targetWater, DistrictName = targetDistrict,
                    VisibleArmyGuid = includeTargetArmy ? 202UL : 0UL
                });
                v.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 101UL, OwnerEmpireIndex = 1, TileIndex = 0, Column = 0, Row = 0,
                    IsLocked = false, MovementSpeed = 4f,
                    OwnCondition = new OwnArmyConditionDto { IsLockedByBattle = false },
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 301UL, MovementRatio = 1f, MovementRatioExact = 1m }
                    }
                });
                if (includeTargetArmy)
                {
                    v.Military.VisibleForeignArmies.Add(new ArmyCompleteState
                    {
                        ArmyGuid = 202UL, OwnerEmpireIndex = 2, TileIndex = 2, Column = 2, Row = 0
                    });
                }
                if (diploState != null)
                {
                    v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
                    {
                        OtherEmpireIndex = 2, DiplomaticState = diploState, ActiveAgreements = agreements
                    });
                }
                return v;
            }

            string ReadCtx(EmpireCompleteHumanView v, string defKind, bool? adjacent = null)
            {
                var req = new BattlePreviewRequestDto
                {
                    ArmyGuid = 101UL,
                    TargetArmyGuid = defKind == "Army" ? 202UL : 0UL,
                    TargetDistrictGuid = defKind != "Army" ? 303UL : 0UL,
                    ExpectedGameId = v.Meta.GameId, ExpectedLoadId = v.Meta.LoadId, ExpectedTurn = v.Meta.Turn
                };
                var dto = new BattlePreviewDto
                {
                    ViewerEmpireIndex = 1, AttackerEmpireIndex = 1, AttackerArmyGuid = 101UL, AttackerTileIndex = 0,
                    Turn = v.Meta.Turn, GameId = v.Meta.GameId, LoadId = v.Meta.LoadId, ResultFrame = 550,
                    DefenderGuid = defKind == "Army" ? 202UL : 303UL, DefenderKind = defKind,
                    DefenderEmpireIndex = 2, BattleTileIndex = 2, AttackerIsAdjacent = adjacent,
                    Succeeded = true, IsValid = false, EngineValid = false, IsFinished = false,
                    RequestStatus = "Completed"
                };
                return InspectionAndMetaToolHandler.PreviewRefusalContext(
                    v, req, dto, _ => Task.FromResult<EmpireCompleteHumanView?>(v), CancellationToken.None)
                    .GetAwaiter().GetResult();
            }

            string visibleHints = ReadCtx(
                MakeView(originWater: true, targetWater: false, targetDistrict: "Extension_Base_Food",
                    targetVis: "LiveVisible", includeTargetArmy: true, diploState: "Peace", agreements: "NonAggression"),
                "Army", adjacent: false);
            Assert(visibleHints.Contains("not adjacent", StringComparison.Ordinal) &&
                   visibleHints.Contains("Visible domain mismatch: attacker is on Water", StringComparison.Ordinal) &&
                   visibleHints.Contains("stands inside built district 'Extension_Base_Food'", StringComparison.Ordinal) &&
                   visibleHints.Contains("Diplomatic state with Empire #2 is Peace (NonAggression active)", StringComparison.Ordinal),
                $"Expected all visible CheckBattleCombinations hints:\n{visibleHints}");

            string adminHint = ReadCtx(
                MakeView(originWater: false, targetWater: false, targetDistrict: "Extension_AdministrativeCenter",
                    targetVis: "LiveVisible", includeTargetArmy: false),
                "District");
            Assert(adminHint.Contains("Administrative Center / Outpost Camp", StringComparison.Ordinal),
                $"Expected visible AdminCenter hint:\n{adminHint}");

            // FoW fail-closed: fogged target tile with secret district/water/peace must disclose zero target hints.
            string fogged = ReadCtx(
                MakeView(originWater: false, targetWater: true, targetDistrict: "SECRET_DISTRICT",
                    targetVis: "ExploredFogged", includeTargetArmy: false, diploState: "Peace", agreements: "NonAggression"),
                "District", adjacent: false);
            Assert(!fogged.Contains("SECRET_DISTRICT", StringComparison.Ordinal) &&
                   !fogged.Contains("domain mismatch", StringComparison.Ordinal) &&
                   !fogged.Contains("not adjacent", StringComparison.Ordinal) &&
                   !fogged.Contains("NonAggression", StringComparison.Ordinal),
                $"Fogged target must disclose zero target/diplomacy refusal hints:\n{fogged}");
        });

        run("SR08-4: Modified and created SR-08 files obey line caps, LF EOL, zero BOM, balanced braces, C# 7.3, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int MaxLines, bool CheckCs73)[]
            {
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.Field.cs", 960, true),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.BattlePreview.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tests/SR08MilTacticalTests.cs", 1000, false)
            };
            foreach (var (rel, maxLines, checkCs73) in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    rel + " must not contain a UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF.");
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} has {lines} lines (cap {maxLines}).");
                string stripped = StripCommentsAndStrings(raw);
                Assert(CountBraces(stripped) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(stripped, @"catch\s*\{\s*\}"), rel + " must not contain empty catch blocks.");
                Assert(!Regex.IsMatch(stripped, @"\?\?\s*0\b") && !Regex.IsMatch(stripped, @"\?\?\s*int\.MaxValue\b"),
                    rel + " must not contain ?? 0 or ?? int.MaxValue.");
                if (checkCs73)
                {
                    Assert(!Regex.IsMatch(stripped, @"\bis\s+not\b") &&
                           !Regex.IsMatch(stripped, @"\bswitch\s*\{") &&
                           !Regex.IsMatch(stripped, @"(?<![A-Za-z0-9_])new\s*\("),
                        rel + " must stay strict C# 7.3 compatible.");
                }
            }
        });
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static int CountBraces(string code)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == '{') depth++;
            else if (c == '}') depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR08-MilTactical assertion failed: " + message);
    }
}
