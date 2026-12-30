using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-24 city-econ feedback closure tests (SR23r2-A FB#3):
/// discloses when city_queue(op="shared") shifts an in-progress queue head from [0] to [>=1].
/// </summary>
public static class SR24CityEconPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR24-CEP-1: FormatSharedParticipationHeadShiftNotice discloses displaced index-0 build factually", () =>
        {
            var prevBuild = new QueuedConstructionDto
            {
                QueueIndex = 0,
                DefinitionName = "Extension_Base_MoneyDistrict",
                LocalizedName = "Market Quarter",
                TargetTileIndex = 42,
                InvestedProductionExact = 125m,
                ProductionCostExact = 268m
            };
            var before = new SettlementCompleteState
            {
                SettlementGuid = 939UL,
                Name = "Carthage",
                Status = "City",
                ConstructionQueue = new List<QueuedConstructionDto> { prevBuild }
            };
            var after = new SettlementCompleteState
            {
                SettlementGuid = 939UL,
                Name = "Carthage",
                Status = "City",
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new()
                    {
                        QueueIndex = 0,
                        DefinitionName = "Extension_ArtificialWonderParticipation_Era4_MachuPicchu",
                        Category = "EmpireWideConstructionParticipation"
                    },
                    new()
                    {
                        QueueIndex = 1,
                        DefinitionName = "Extension_Base_MoneyDistrict",
                        LocalizedName = "Market Quarter",
                        TargetTileIndex = 42,
                        InvestedProductionExact = 125m,
                        ProductionCostExact = 268m
                    }
                }
            };

            string? notice = EditableQueueToolHandler.FormatSharedParticipationHeadShiftNotice(before, after);
            Assert(notice != null &&
                   notice.Contains("Shared Participation Paused Prior Head", StringComparison.Ordinal) &&
                   notice.Contains("MachuPicchu", StringComparison.Ordinal) &&
                   notice.Contains("Market Quarter", StringComparison.Ordinal) &&
                   notice.Contains("`125/268` Ind invested", StringComparison.Ordinal) &&
                   notice.Contains("from `[0]` to `[1]`", StringComparison.Ordinal) &&
                   notice.Contains("`0 Ind/t`", StringComparison.Ordinal) &&
                   notice.Contains("city_queue(cityId=\"939\", op=\"move\", from=0, to=1)", StringComparison.Ordinal) &&
                   notice.Contains("op=\"remove\", index=0", StringComparison.Ordinal),
                $"Unexpected shared-head shift notice: {notice}");

            // Uninvested head still discloses displacement without fabricating numbers.
            after.ConstructionQueue[1].InvestedProductionExact = null;
            after.ConstructionQueue[1].ProductionCostExact = null;
            string? noProgress = EditableQueueToolHandler.FormatSharedParticipationHeadShiftNotice(before, after);
            Assert(noProgress != null &&
                   !noProgress.Contains("Ind invested", StringComparison.Ordinal) &&
                   noProgress.Contains("from `[0]` to `[1]`", StringComparison.Ordinal),
                $"Missing progress must not fabricate numbers: {noProgress}");

            // Negative controls: empty prior queue, non-participation head, unchanged count, already queued, missing shifted row.
            var emptyBefore = new SettlementCompleteState { SettlementGuid = 939UL };
            Assert(EditableQueueToolHandler.FormatSharedParticipationHeadShiftNotice(emptyBefore, after) == null,
                "Empty prior queue must not report a displaced head.");
            var nonSharedAfter = new SettlementCompleteState
            {
                SettlementGuid = 939UL,
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, DefinitionName = "Extension_Base_ScienceDistrict", Category = "District" },
                    after.ConstructionQueue[1]
                }
            };
            Assert(EditableQueueToolHandler.FormatSharedParticipationHeadShiftNotice(before, nonSharedAfter) == null,
                "Non-participation head must return null.");
            Assert(EditableQueueToolHandler.FormatSharedParticipationHeadShiftNotice(before, before) == null,
                "Unchanged queue count must return null.");
            var dupBefore = new SettlementCompleteState
            {
                SettlementGuid = 939UL,
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    prevBuild,
                    new() { QueueIndex = 1, DefinitionName = "Extension_ArtificialWonderParticipation_Era4_MachuPicchu", Category = "EmpireWideConstructionParticipation" }
                }
            };
            Assert(EditableQueueToolHandler.FormatSharedParticipationHeadShiftNotice(dupBefore, after) == null,
                "Pre-existing participation row must return null.");
            var missingShiftAfter = new SettlementCompleteState
            {
                SettlementGuid = 939UL,
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    after.ConstructionQueue[0],
                    new() { QueueIndex = 1, DefinitionName = "Extension_Base_Other", TargetTileIndex = 99 }
                }
            };
            Assert(EditableQueueToolHandler.FormatSharedParticipationHeadShiftNotice(before, missingShiftAfter) == null,
                "Missing shifted prior head must return null.");
        });

        run("SR24-CEP-2: QueueExecution wiring, build-menu hint, and hygiene checks", () =>
        {
            string root = FindRepoRoot();
            string exec = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Queues/QueueExecution.cs"));
            string diag = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Queues/CityQueueDiagnostics.cs"));
            string menu = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs"));
            Assert(exec.Contains("plan.Operation == \"shared\"", StringComparison.Ordinal) &&
                   exec.Contains("FormatSharedParticipationHeadShiftNotice(previous,updated)", StringComparison.Ordinal) &&
                   diag.Contains("FormatNewlyPlacedSharedWonderNotice", StringComparison.Ordinal) &&
                   menu.Contains("if inserted at `[0]`, it pauses the current head at `0 Ind/t`", StringComparison.Ordinal),
                "Missing SR-24 shared-queue pause disclosure wiring.");

            var targets = new (string Rel, int Cap, bool PureLf)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Queues/CityQueueDiagnostics.cs", 500, false),
                ("src/HumankindArena.Orchestrator/Tools/Queues/QueueExecution.cs", 500, true),
                ("src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs", 900, true),
                ("src/HumankindArena.Orchestrator/Tests/SR24CityEconPatchTests.cs", 200, true)
            };
            foreach (var (rel, cap, pureLf) in targets)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                if (pureLf) Assert(!raw.Contains('\r'), $"{rel} must remain pure LF.");
                else Assert(raw.Contains("\r\n", StringComparison.Ordinal), $"{rel} must preserve CRLF.");
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= cap, $"{rel} exceeded line cap: {lines}/{cap}.");
                string code = StripCommentsAndStrings(raw);
                Assert(code.Count(c => c == '{') == code.Count(c => c == '}'), $"{rel} has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant),
                    $"{rel} contains forbidden null-coalesce zero.");
                Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant),
                    $"{rel} contains forbidden empty catch.");
            }
        });
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR24CityEconPatchTests assertion failed: " + message);
    }
}
