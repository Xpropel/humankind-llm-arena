using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 30 Track 3 (Observer Single-CSP, ActionAudit Mixed-Schema Dedup, LiveUnitPanel Delegation +
/// LiveEmpirePreviewPanel BattleUnit Redirect &amp; Offline Veterancy, Wonder/Preparation Diagnostics,
/// WebDashboard Parity UI &amp; CSP/Referrer, ParityInspector Squadron/Settlement Hardening &amp; Counters,
/// and ResearchExport Tie-Aware Competition Ranking) offline unit tests.
/// </summary>
public static class Round30OrchestratorAndPlatform20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(Round30OrchestratorAndPlatform20Tests).Assembly.Location) ?? string.Empty,
            Directory.GetCurrentDirectory()
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string ReadRepo(string relPath) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));

    private static Assembly LoadWebDashboardAssembly()
    {
        string repo = FindRepoRoot();
        string rel = Path.Combine(repo, "src", "HumankindArena.WebDashboard", "bin", "Release", "net8.0", "HumankindArena.WebDashboard.dll");
        if (File.Exists(rel)) return Assembly.LoadFrom(rel);
        string dbg = Path.Combine(repo, "src", "HumankindArena.WebDashboard", "bin", "Debug", "net8.0", "HumankindArena.WebDashboard.dll");
        if (File.Exists(dbg)) return Assembly.LoadFrom(dbg);
        throw new FileNotFoundException("HumankindArena.WebDashboard.dll not built; run dotnet build first.");
    }

    private static EmpireCompleteHumanView BuildView(int seat = 1, int turn = 40, int frame = 500)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new()
            {
                EmpireIndex = seat, Turn = turn, IsAlive = true, IsReady = false,
                NumberOfMajorEmpires = 4, GameId = "r30-game", LoadId = "r30-load",
                BridgeVersion = "0.6.20", SandboxFrame = frame,
                WorldWidth = 10, WorldHeight = 10, WorldWrap = true,
                KnownFameStandings = Enumerable.Range(0, 4).Select(i => new FameStandingDto
                {
                    EmpireIndex = i, IsSelf = i == seat, IsAlive = true, EmpireName = $"Empire{i}", Rank = i + 1
                }).ToList()
            },
            Economy = new()
            {
                MoneyStock = 1200f, MoneyStockExact = 1200m,
                InfluenceStock = 800f, InfluenceStockExact = 800m,
                MoneyNet = 20f, InfluenceNet = 15f, ResearchNet = 30f, Stability = 85f
            }
        };
        v.Map.HexTilesIncluded = true;
        return v;
    }

    private static void WriteGzipJson(string path, object payload)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var fs = File.Create(path);
        using var gz = new GZipStream(fs, CompressionLevel.Fastest);
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        gz.Write(bytes, 0, bytes.Length);
    }

    public static void Register(Action<string, Action> run)
    {
        // R30-1 (P0-1 Platform): ExportWatchPacker.cs replaces existing CSP meta tag cleanly (single CSP, zero duplicate)
        run("R30-1 (P0-1): Observer ExportWatchPacker.cs replaces index.html CSP meta tag via Patch() without duplicate tags", () =>
        {
            string packer = ReadRepo("tools/Observer/Src/ExportWatchPacker.cs");
            Assert(packer.Contains("html = Patch(html, CspMetaRegex, policy);", StringComparison.Ordinal) &&
                   packer.Contains("CspMetaRegex", StringComparison.Ordinal) &&
                   !packer.Contains(@"html = html.Replace(""<head>"", ""<head>\n"" + policy", StringComparison.Ordinal),
                "ExportWatchPacker.cs must replace the existing CSP meta tag via Patch() instead of injecting a duplicate under <head>.");

            string indexHtml = ReadRepo("src/HumankindArena.WebDashboard/wwwroot/index.html");
            var matches = Regex.Matches(indexHtml, @"<meta\s+http-equiv=""Content-Security-Policy""[^>]*>", RegexOptions.IgnoreCase);
            Assert(matches.Count == 1, $"index.html must contain exactly 1 CSP meta tag for ExportWatchPacker Patch() (found {matches.Count}).");

            string selfTests = ReadRepo("tools/Observer/Src/ObserverSelfTest.ExportWatch.cs");
            Assert(selfTests.Contains("script-src 'unsafe-inline'", StringComparison.Ordinal) &&
                   selfTests.Contains("script-src 'self'", StringComparison.Ordinal) &&
                   selfTests.Contains("Content-Security-Policy", StringComparison.Ordinal),
                "ObserverSelfTest.ExportWatch.cs must assert single CSP tag, unsafe-inline script-src, and absence of competing script-src 'self'.");
        });

        // R30-2 (P0-2 Platform): ActionAuditExport symmetric dual-key timeout deduplication in both mixed-schema orderings
        run("R30-2 (P0-2): ActionAuditExport deduplicates mixed-schema timeouts symmetrically while preserving orphan timeouts", () =>
        {
            var webAsm = LoadWebDashboardAssembly();
            var svcType = webAsm.GetType("HumankindArena.WebDashboard.LiveTelemetryService")!;
            string tempRoot = Path.Combine(Path.GetTempPath(), "hk_r30_audit_" + Guid.NewGuid().ToString("N")[..8]);
            string runDir = Path.Combine(tempRoot, "run_mixed");
            Directory.CreateDirectory(runDir);
            try
            {
                File.WriteAllText(Path.Combine(runDir, "match_manifest.json"), JsonSerializer.Serialize(new
                {
                    Status = "Completed", NumberOfMajorEmpires = 2,
                    RedactedConfig = new { PlayerSeats = new[] { 0 }, DefaultModelProfile = new { Model = "gpt-5.4" } }
                }));

                // 3 distinct tool_calls timeouts covering mixed schema combinations:
                // 1) tc-legacy-first: ONLY ToolCallId in tool_calls, BOTH ToolCallId+ReceiptId in action_audit (previous bug double-counted!)
                // 2) tc-both-first: BOTH ToolCallId+ReceiptId in tool_calls, ONLY ToolCallId in action_audit
                // 3) tc-rcpt-only: ONLY ReceiptId in tool_calls, BOTH in action_audit, then ONLY ToolCallId in action_audit
                File.WriteAllText(Path.Combine(runDir, "tool_calls.jsonl"),
                    JsonSerializer.Serialize(new { Turn = 1, Round = 1, EmpireIndex = 0, ToolCallId = "tc-legacy-first", ToolName = "move_army", Succeeded = false, ErrorCode = "BridgeTimeout", IsTimeout = true }) + "\n" +
                    JsonSerializer.Serialize(new { Turn = 1, Round = 2, EmpireIndex = 0, ToolCallId = "tc-both-first", ReceiptId = "rcpt-2", ToolName = "city_queue", Succeeded = false, ErrorCode = "Timeout", IsTimeout = true }) + "\n" +
                    JsonSerializer.Serialize(new { Turn = 1, Round = 3, EmpireIndex = 0, ReceiptId = "rcpt-3", ToolName = "attack", Succeeded = false, ErrorCode = "BridgeTimeout", IsTimeout = true }) + "\n");

                // action_audit has duplicates of all 3 above + 1 audit-only mixed-schema pair (counted ONCE) + 1 orphan (counted ONCE) = 5 total!
                File.WriteAllText(Path.Combine(runDir, "action_audit.jsonl"),
                    JsonSerializer.Serialize(new { Turn = 1, Round = 1, EmpireIndex = 0, ToolCallId = "tc-legacy-first", ReceiptId = "rcpt-1", ActionType = "move_army", IsTimeout = true }) + "\n" +
                    JsonSerializer.Serialize(new { Turn = 1, Round = 1, EmpireIndex = 0, ReceiptId = "rcpt-1", ActionType = "move_army", IsTimeout = true }) + "\n" +
                    JsonSerializer.Serialize(new { Turn = 1, Round = 2, EmpireIndex = 0, ToolCallId = "tc-both-first", ActionType = "enqueue_construction", IsTimeout = true }) + "\n" +
                    JsonSerializer.Serialize(new { Turn = 1, Round = 3, EmpireIndex = 0, ToolCallId = "tc-rcpt-only", ReceiptId = "rcpt-3", ActionType = "attack", IsTimeout = true }) + "\n" +
                    JsonSerializer.Serialize(new { Turn = 1, Round = 3, EmpireIndex = 0, ToolCallId = "tc-rcpt-only", ActionType = "attack", IsTimeout = true }) + "\n" +
                    JsonSerializer.Serialize(new { Turn = 2, Round = 1, EmpireIndex = 0, ToolCallId = "tc-audit-only", ActionType = "move_army", IsTimeout = true }) + "\n" +
                    JsonSerializer.Serialize(new { Turn = 2, Round = 1, EmpireIndex = 0, ToolCallId = "tc-audit-only", ReceiptId = "rcpt-audit-only", ActionType = "move_army", IsTimeout = true }) + "\n" +
                    JsonSerializer.Serialize(new { Turn = 2, Round = -1, EmpireIndex = 0, ActionType = "end_turn_barrier", IsTimeout = true }) + "\n");

                using var svc = (IDisposable)Activator.CreateInstance(svcType, new object?[] { tempRoot, "http://127.0.0.1:18765" })!;
                using var ms = new MemoryStream();
                ((System.Threading.Tasks.Task)svcType.GetMethod("StreamActionAuditCsvAsync")!.Invoke(svc, new object?[]
                {
                    "run_mixed", Path.Combine(runDir, "tool_calls.jsonl"), ms, CancellationToken.None
                })!).GetAwaiter().GetResult();
                string csv = Encoding.UTF8.GetString(ms.ToArray()).Trim();
                string[] lines = csv.Split('\n');
                Assert(lines.Length == 2, $"Expected header + 1 seat row, got:\n{csv}");
                string[] cols = lines[1].Trim().Split(',');
                Assert(cols[^2] == "5", $"Expected exactly 5 deduplicated timeouts (3 tool_calls + 1 audit-only mixed pair + 1 orphan), got {cols[^2]}: {lines[1]}");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        });

        // R30-3 (P0-3 Orchestrator): LiveUnitPanel delegation + schema hint + BattleUnit out-of-scope redirect + offline veterancy card
        run("R30-3 (P0-3): LiveUnitPanel delegates to EnginePanelInspector, LiveEmpirePreviewPanel redirects tactical buIds & serves offline veterancy", () =>
        {
            // (a) Source-level verification of LiveUnitPanel delegation & removal of duplicate builder
            string liveUnitSrc = ReadRepo("src/HumankindArena.Orchestrator/Tools/LiveUnitPanel.cs");
            Assert(liveUnitSrc.Contains("EnginePanelInspector.TryRenderOwnBattleUnitInspection(view, id)", StringComparison.Ordinal) &&
                   !liveUnitSrc.Contains("TryBuildOwnTacticalBattleUnitCard", StringComparison.Ordinal),
                "LiveUnitPanel.cs must delegate directly to EnginePanelInspector.TryRenderOwnBattleUnitInspection without stale duplicate helper.");

            // (b) Schema hint clarity + preserves <1450 char cap from R21
            var pal = TurnToolCatalog.EvaluateDynamicPalette(BuildView(seat: 0), new HashSet<string>());
            int vpIdx = pal.ActiveToolNames.IndexOf("view_panel");
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(pal.OpenAiTools[vpIdx])))
            {
                string desc = doc.RootElement.GetProperty("function").GetProperty("parameters")
                    .GetProperty("properties").GetProperty("targetId").GetProperty("description").GetString() ?? string.Empty;
                Assert(desc.Contains("veterancy:<strategicUnitId> (live bridge; XP/Veterancy snapshot on unit:<id>)", StringComparison.Ordinal),
                    $"view_panel targetId schema missing clarified veterancy hint: {desc}");
                Assert(desc.Length < 1450,
                    $"view_panel targetId description must stay < 1450 chars (got {desc.Length}).");
            }

            // (c) Runtime delegation of LiveUnitPanel.ReadAsync + BattleUnit redirect + offline veterancy
            var v = BuildView(seat: 1, turn: 40, frame: 600);
            v.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 5001UL, OwnerEmpireIndex = 1, Column = 5, Row = 6, TileIndex = 65, State = "Idle",
                Units = new()
                {
                    new UnitCompleteState
                    {
                        UnitGuid = 3752UL, DefinitionName = "Unit_Spearman", LocalizedName = "Spearman",
                        VeterancyLevel = 2f, Experience = 24.5f, HealthRatio = 0.9f, CombatStrength = 28f,
                        OwnCondition = new OwnUnitConditionDto
                        {
                            IsMaxVeterancyLevel = false, ExperienceToNextLevelExact = 15.5m, ExperienceThresholdExact = 40m
                        }
                    },
                    new UnitCompleteState
                    {
                        UnitGuid = 3753UL, DefinitionName = "Unit_Knight", LocalizedName = "Knight",
                        VeterancyLevel = 3f, Experience = 100f, HealthRatio = 1f, CombatStrength = 40f,
                        OwnCondition = new OwnUnitConditionDto
                        {
                            IsMaxVeterancyLevel = true, ExperienceToNextLevelExact = 0m, ExperienceThresholdExact = 100m
                        }
                    }
                }
            });
            v.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9001UL, BattleState = "ContenderRound", CurrentRound = 2, MaximumRoundCount = 6,
                AttackerEmpireIndex = 1, DefenderEmpireIndex = 2,
                BattleUnits = new()
                {
                    new() { OwnBattleUnitGuid = 7701UL, EmpireIndex = 1, DefinitionName = "Unit_Spearman", LocalizedName = "Spearman", Column = 5, Row = 6, TileIndex = 65, CombatHealthRatio = 0.9f, IsVisibleToViewer = true, State = "Idle" },
                    new() { OwnBattleUnitGuid = 7702UL, EmpireIndex = 1, DefinitionName = "Unit_Militia", LocalizedName = "Militia", Column = 4, Row = 6, TileIndex = 64, CombatHealthRatio = 1f, IsVisibleToViewer = true, State = "Idle" },
                    new() { OwnBattleUnitGuid = 7799UL, EmpireIndex = 2, DefinitionName = "Unit_Enemy", LocalizedName = "Enemy", Column = 6, Row = 6, TileIndex = 66, CombatHealthRatio = 1f, IsVisibleToViewer = true, State = "Idle" }
                },
                Report = new BattleReportDto
                {
                    Units = new()
                    {
                        new() { BattleUnitGuid = 7701UL, UnitGuid = 3752UL, ArmyGuid = 5001UL, EmpireIndex = 1, DefinitionName = "Unit_Spearman", LocalizedName = "Spearman", Column = 5, Row = 6, TileIndex = 65, HealthRatio = 0.9f, IsVisibleToViewer = true, BattleUnitState = "Idle" },
                        new() { BattleUnitGuid = 7702UL, UnitGuid = 0UL, ArmyGuid = 5999UL, EmpireIndex = 1, DefinitionName = "Unit_Militia", LocalizedName = "Militia", Column = 4, Row = 6, TileIndex = 64, HealthRatio = 1f, IsVisibleToViewer = true, BattleUnitState = "Idle" },
                        new() { BattleUnitGuid = 7799UL, UnitGuid = 9999UL, ArmyGuid = 8888UL, EmpireIndex = 2, DefinitionName = "Unit_Enemy", LocalizedName = "Enemy", Column = 6, Row = 6, TileIndex = 66, HealthRatio = 1f, IsVisibleToViewer = true, BattleUnitState = "Idle" }
                    }
                }
            });

            // LiveUnitPanel delegates directly to EnginePanelInspector.TryRenderOwnBattleUnitInspection
            string? expectedCard = EnginePanelInspector.TryRenderOwnBattleUnitInspection(v, 7701UL);
            var delegated = LiveUnitPanel.ReadAsync(v, 1, 40, "unit:7701", null, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(expectedCard != null && delegated.Succeeded && delegated.Feedback == "[Panel page 1/1]\n" + expectedCard,
                $"LiveUnitPanel must return EnginePanelInspector.TryRenderOwnBattleUnitInspection output:\nGOT={delegated.Feedback}\nEXP={expectedCard}");
            var foreignUnit = LiveUnitPanel.ReadAsync(v, 1, 40, "unit:7799", null, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!foreignUnit.Succeeded && foreignUnit.ErrorCode == "UnitUnavailable",
                "Foreign tactical BattleUnit must fail closed with UnitUnavailable.");

            // LiveEmpirePreviewPanel: tactical buId redirect (linked to OwnArmies) for veterancy & unit_props
            var vetLinkedBu = LiveEmpirePreviewPanel.ReadAsync(v, 1, 40, "military", "veterancy:7701", null, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!vetLinkedBu.Succeeded && vetLinkedBu.ErrorCode == "EmpirePreviewOutOfScope" &&
                   vetLinkedBu.Feedback.Contains("unit:7701", StringComparison.Ordinal) &&
                   vetLinkedBu.Feedback.Contains("unit:3752", StringComparison.Ordinal) &&
                   vetLinkedBu.Feedback.Contains("veterancy:3752", StringComparison.Ordinal),
                $"Expected tactical->strategic redirect for veterancy:7701, got: {vetLinkedBu.Feedback}");

            var propsLinkedBu = LiveEmpirePreviewPanel.ReadAsync(v, 1, 40, "military", "unit_props:7701", null, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!propsLinkedBu.Succeeded && propsLinkedBu.ErrorCode == "EmpirePreviewOutOfScope" &&
                   propsLinkedBu.Feedback.Contains("unit:7701", StringComparison.Ordinal) &&
                   propsLinkedBu.Feedback.Contains("unit_props:3752", StringComparison.Ordinal),
                $"Expected tactical->strategic redirect for unit_props:7701, got: {propsLinkedBu.Feedback}");

            // LiveEmpirePreviewPanel: tactical virtual militia buId redirect
            var vetMilitiaBu = LiveEmpirePreviewPanel.ReadAsync(v, 1, 40, "military", "veterancy:7702", null, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!vetMilitiaBu.Succeeded && vetMilitiaBu.ErrorCode == "EmpirePreviewOutOfScope" &&
                   vetMilitiaBu.Feedback.Contains("unit:7702", StringComparison.Ordinal) &&
                   vetMilitiaBu.Feedback.Contains("militia", StringComparison.OrdinalIgnoreCase),
                $"Expected militia redirect for veterancy:7702, got: {vetMilitiaBu.Feedback}");

            // LiveEmpirePreviewPanel: foreign BattleUnit MUST NOT leak battleId, buId hint, or foreign unitId!
            var vetForeignBu = LiveEmpirePreviewPanel.ReadAsync(v, 1, 40, "military", "veterancy:7799", null, null, CancellationToken.None).GetAwaiter().GetResult();
            var vetUnknown = LiveEmpirePreviewPanel.ReadAsync(v, 1, 40, "military", "veterancy:123456", null, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!vetForeignBu.Succeeded && vetForeignBu.ErrorCode == "EmpirePreviewOutOfScope" &&
                   vetForeignBu.Feedback == vetUnknown.Feedback &&
                   !vetForeignBu.Feedback.Contains("9001", StringComparison.Ordinal) &&
                   !vetForeignBu.Feedback.Contains("9999", StringComparison.Ordinal),
                $"Foreign BattleUnit must be indistinguishable from unknown ID: {vetForeignBu.Feedback}");

            // LiveEmpirePreviewPanel: offline snapshot Veterancy card for own strategic unit (regular + max level)
            var vetOffline = LiveEmpirePreviewPanel.ReadAsync(v, 1, 40, "military", "veterancy:3752", null, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(vetOffline.Succeeded &&
                   vetOffline.Feedback.Contains("VeterancyLevel**: `2`", StringComparison.Ordinal) &&
                   vetOffline.Feedback.Contains("XP**: `24.5`", StringComparison.Ordinal) &&
                   vetOffline.Feedback.Contains("ExperienceToNextLevel**: `15.5`", StringComparison.Ordinal) &&
                   vetOffline.Feedback.Contains("ExperienceThreshold**: `40`", StringComparison.Ordinal) &&
                   vetOffline.Feedback.Contains("AlreadyAppliedEffects", StringComparison.Ordinal) &&
                   vetOffline.Feedback.Contains("NextEffectsToUnlock", StringComparison.Ordinal) &&
                   vetOffline.Feedback.Contains("live bridge", StringComparison.OrdinalIgnoreCase),
                $"Offline veterancy:3752 card mismatch:\n{vetOffline.Feedback}");

            var vetMaxOffline = LiveEmpirePreviewPanel.ReadAsync(v, 1, 40, "military", "veterancy:3753", null, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(vetMaxOffline.Succeeded &&
                   vetMaxOffline.Feedback.Contains("IsMaxLevel**: `true`", StringComparison.Ordinal) &&
                   vetMaxOffline.Feedback.Contains("MaxLevel", StringComparison.Ordinal),
                $"Offline max-level veterancy:3753 card mismatch:\n{vetMaxOffline.Feedback}");
        });

        // R30-4 (P0-4 Orchestrator): CityQueueWonderPlacement sample tiles + PreparationOrder unavailable diagnostics
        run("R30-4 (P0-4): CityQueueWonderPlacement reports ValidTileCount/ExclusionRadius/sample tiles & PreparationOrder reports Alive/Frame/UnavailableSections/Reason", () =>
        {
            var previewWithTiles = new WonderPlacementPreviewDto
            {
                Succeeded = true, ValidTileCount = 7, ExclusionRadius = 3,
                ValidTiles = new()
                {
                    new() { TileIndex = 55, Column = 5, Row = 5 },
                    new() { TileIndex = 12, Column = 2, Row = 1 },
                    new() { TileIndex = 34, Column = 4, Row = 3 },
                    new() { TileIndex = 23, Column = 3, Row = 2 },
                    new() { TileIndex = 66, Column = 6, Row = 6 },
                    new() { TileIndex = 45, Column = 5, Row = 4 }
                }
            };
            string msgWithTiles = EditableQueueToolHandler.FormatInvalidWonderPlacementMessage(99, "Wonder_Pyramids", 101UL, previewWithTiles);
            Assert(msgWithTiles.Contains("ValidTileCount=7", StringComparison.Ordinal) &&
                   msgWithTiles.Contains("ExclusionRadius=3", StringComparison.Ordinal) &&
                   msgWithTiles.Contains("SampleLegalTiles=[(2,1), (3,2), (4,3), (5,4), (5,5)]", StringComparison.Ordinal) &&
                   !msgWithTiles.Contains("(6,6)", StringComparison.Ordinal),
                $"Wonder placement diagnostic must sort by TileIndex and cap at 5 samples: {msgWithTiles}");

            var previewZero = new WonderPlacementPreviewDto { Succeeded = true, ValidTileCount = 0, ExclusionRadius = null };
            string msgZero = EditableQueueToolHandler.FormatInvalidWonderPlacementMessage(99, "Wonder_Colossus", 101UL, previewZero);
            Assert(msgZero.Contains("ValidTileCount=0", StringComparison.Ordinal) &&
                   !msgZero.Contains("ExclusionRadius", StringComparison.Ordinal) &&
                   msgZero.Contains("SampleLegalTiles=[]", StringComparison.Ordinal),
                $"Zero-site wonder diagnostic must report ValidTileCount=0 and omit null ExclusionRadius: {msgZero}");

            // PreparationOrder unavailable-tool diagnostics across all failure modes
            var vExcluded = BuildView(seat: 2, turn: 18, frame: 312);
            var palExcluded = TurnToolCatalog.EvaluateDynamicPalette(vExcluded, new HashSet<string>());
            string diagExcluded = PreparationOrder.FormatToolUnavailableDiagnostic(2, "claim_wonder", 18, vExcluded, true, palExcluded);
            Assert(diagExcluded.Contains("E2 claim_wonder is unavailable at T18", StringComparison.Ordinal) &&
                   diagExcluded.Contains("Alive=True", StringComparison.Ordinal) &&
                   diagExcluded.Contains("Frame=312", StringComparison.Ordinal) &&
                   diagExcluded.Contains("UnavailableSections=[]", StringComparison.Ordinal) &&
                   diagExcluded.Contains("Reason=" + palExcluded.ExcludedToolsWithReason["claim_wonder"], StringComparison.Ordinal),
                $"PreparationOrder excluded-tool diagnostic mismatch: {diagExcluded}");

            var vDead = BuildView(seat: 0, turn: 25, frame: 444);
            vDead.Meta.IsAlive = false;
            vDead.UnavailableSections.Add("Military");
            vDead.UnavailableSections.Add("Diplomacy");
            var palDead = TurnToolCatalog.EvaluateDynamicPalette(vDead, new HashSet<string>());
            string diagDead = PreparationOrder.FormatToolUnavailableDiagnostic(0, "end_turn", 25, vDead, true, palDead);
            Assert(diagDead.Contains("Alive=False", StringComparison.Ordinal) &&
                   diagDead.Contains("Frame=444", StringComparison.Ordinal) &&
                   diagDead.Contains("UnavailableSections=[Military,Diplomacy]", StringComparison.Ordinal) &&
                   diagDead.Contains("Reason=EmpireNotAlive", StringComparison.Ordinal),
                $"PreparationOrder dead/unavailable diagnostic mismatch: {diagDead}");

            string diagUnknown = PreparationOrder.FormatToolUnavailableDiagnostic(0, "nonexistent_tool", 25, vExcluded, false, palExcluded);
            Assert(diagUnknown.Contains("Reason=UnknownToolSpec", StringComparison.Ordinal),
                $"PreparationOrder unknown-spec diagnostic mismatch: {diagUnknown}");
        });

        // R30-5 (P1-1 Platform): research.html CSP/referrer alignment + Parity card + app.js XSS-safe parity wiring
        run("R30-5 (P1-1): WebDashboard research.html aligns CSP/referrer & surfaces parity card; app.js wires XSS-safe parity renderer", () =>
        {
            string html = ReadRepo("src/HumankindArena.WebDashboard/wwwroot/research.html");
            var cspMatch = Regex.Match(html, @"<meta\s+http-equiv=""Content-Security-Policy""\s+content=""([^""]+)""", RegexOptions.IgnoreCase);
            Assert(cspMatch.Success &&
                   cspMatch.Groups[1].Value.Contains("form-action 'none'", StringComparison.Ordinal) &&
                   cspMatch.Groups[1].Value.Contains("script-src 'self'", StringComparison.Ordinal),
                "research.html CSP must include form-action 'none' and strict script-src 'self'.");
            Assert(html.Contains(@"<meta name=""referrer"" content=""no-referrer""", StringComparison.OrdinalIgnoreCase),
                "research.html must include <meta name=\"referrer\" content=\"no-referrer\">.");
            Assert(html.Contains("id=\"parityAuditCard\"", StringComparison.Ordinal) &&
                   html.Contains("id=\"parityTurnInput\"", StringComparison.Ordinal) &&
                   html.Contains("id=\"paritySeatInput\"", StringComparison.Ordinal) &&
                   html.Contains("id=\"btnRunParityCheck\"", StringComparison.Ordinal) &&
                   html.Contains("id=\"parityApiLink\"", StringComparison.Ordinal) &&
                   html.Contains("rel=\"noopener noreferrer\"", StringComparison.Ordinal) &&
                   html.Contains("id=\"parityResultBox\"", StringComparison.Ordinal),
                "research.html must expose the complete Parity & FoW audit card inside #paneAudit.");

            string js = ReadRepo("src/HumankindArena.WebDashboard/wwwroot/app.js");
            Assert(js.Contains("function syncParityControls(", StringComparison.Ordinal) &&
                   js.Contains("async function runParityCheck()", StringComparison.Ordinal) &&
                   js.Contains("encodeURIComponent(runId)", StringComparison.Ordinal) &&
                   js.Contains("/parity", StringComparison.Ordinal) &&
                   js.Contains("turnsInspected", StringComparison.Ordinal) &&
                   js.Contains("turnsWithGodView", StringComparison.Ordinal) &&
                   js.Contains("seatsInspected", StringComparison.Ordinal) &&
                   js.Contains("frameMismatchCount", StringComparison.Ordinal) &&
                   js.Contains("yieldMismatchCount", StringComparison.Ordinal) &&
                   js.Contains("fowViolationCount", StringComparison.Ordinal) &&
                   js.Contains("esc(data.runId)", StringComparison.Ordinal) &&
                   js.Contains("esc(m.metric)", StringComparison.Ordinal) &&
                   !Regex.IsMatch(js, @"onclick\s*=\s*""", RegexOptions.IgnoreCase),
                "app.js must wire syncParityControls/runParityCheck with full KPIs, escaped rendering, and zero inline onclick.");
        });

        // R30-6 (P1-2 Platform): ParityInspector VisibleForeignSquadrons + SettlementOwnership + diagnostic counters + zero WorldSeed
        run("R30-6 (P1-2): ParityInspector flags VisibleForeignSquadrons & SettlementOwnership leaks, emits GodView/seat counters & zero WorldSeed", () =>
        {
            var webAsm = LoadWebDashboardAssembly();
            var svcType = webAsm.GetType("HumankindArena.WebDashboard.LiveTelemetryService")!;
            string tempRoot = Path.Combine(Path.GetTempPath(), "hk_r30_parity_" + Guid.NewGuid().ToString("N")[..8]);
            string cleanRun = Path.Combine(tempRoot, "run_clean");
            string dirtyRun = Path.Combine(tempRoot, "run_dirty");
            string emptyRun = Path.Combine(tempRoot, "run_empty");
            Directory.CreateDirectory(cleanRun);
            Directory.CreateDirectory(dirtyRun);
            Directory.CreateDirectory(emptyRun);
            try
            {
                // Clean run: turn 1 WITH GodView (2 seats) + turn 2 WITHOUT GodView (1 seat) -> turnsWithGodView=1, turnsWithoutGodView=1, seatsInspected=3
                File.WriteAllText(Path.Combine(cleanRun, "match_manifest.json"), JsonSerializer.Serialize(new { Status = "Completed", GameId = "g30", LoadId = "l30" }));
                WriteGzipJson(Path.Combine(cleanRun, "turns", "turn_0001", "god_view_summary.json.gz"), new
                {
                    Overview = new
                    {
                        GameId = "g30", LoadId = "l30", Turn = 1, SandboxFrame = 100, NumberOfMajorEmpires = 2, WorldSeed = 11223344,
                        MajorEmpires = new[]
                        {
                            new { EmpireIndex = 0, EraIndex = 1, FameExact = 100m, CityCount = 1, ArmyCount = 0 },
                            new { EmpireIndex = 1, EraIndex = 1, FameExact = 90m, CityCount = 1, ArmyCount = 0 }
                        }
                    }
                });
                WriteGzipJson(Path.Combine(cleanRun, "turns", "turn_0001", "empire_0", "human_view.json.gz"), new
                {
                    Meta = new { EmpireIndex = 0, GameId = "g30", LoadId = "l30", Turn = 1, SandboxFrame = 100, NumberOfMajorEmpires = 2, OwnFameExact = 100m, WorldSeed = 11223344 },
                    EraAndCulture = new { CurrentEraIndex = 1 },
                    Settlements = new[] { new { Status = "City", OwnerEmpireIndex = 0 } },
                    Map = new { HexTilesIncluded = true, ExploredHexTiles = new[] { new { TileIndex = 5, VisibilityState = "LiveVisible" } } },
                    Military = new
                    {
                        OwnArmies = Array.Empty<object>(),
                        VisibleForeignSquadrons = new[] { new { OwnerEmpireIndex = 1, TileIndex = 5, OwnCondition = (object?)null } }
                    }
                });
                WriteGzipJson(Path.Combine(cleanRun, "turns", "turn_0001", "empire_1", "human_view.json.gz"), new
                {
                    Meta = new { EmpireIndex = 1, GameId = "g30", LoadId = "l30", Turn = 1, SandboxFrame = 100, NumberOfMajorEmpires = 2, OwnFameExact = 90m },
                    EraAndCulture = new { CurrentEraIndex = 1 },
                    Settlements = new[] { new { Status = "City" } }, // omitted OwnerEmpireIndex must remain clean!
                    Map = new { HexTilesIncluded = true, ExploredHexTiles = new[] { new { TileIndex = 6, VisibilityState = "LiveVisible" } } },
                    Military = new { OwnArmies = Array.Empty<object>() }
                });
                WriteGzipJson(Path.Combine(cleanRun, "turns", "turn_0002", "empire_0", "human_view.json.gz"), new
                {
                    Meta = new { EmpireIndex = 0, GameId = "g30", LoadId = "l30", Turn = 2, SandboxFrame = 120, NumberOfMajorEmpires = 2 },
                    Settlements = new[] { new { Status = "City", OwnerEmpireIndex = 0 } },
                    Map = new { HexTilesIncluded = true, ExploredHexTiles = new[] { new { TileIndex = 5, VisibilityState = "LiveVisible" } } }
                });

                // Dirty run: VisibleForeignSquadrons leaks (own seat + non-null OwnCondition + fogged tile) + foreign SettlementOwnership
                File.WriteAllText(Path.Combine(dirtyRun, "match_manifest.json"), JsonSerializer.Serialize(new { Status = "Completed", GameId = "g30", LoadId = "l30" }));
                WriteGzipJson(Path.Combine(dirtyRun, "turns", "turn_0001", "empire_0", "human_view.json.gz"), new
                {
                    Meta = new { EmpireIndex = 0, GameId = "g30", LoadId = "l30", Turn = 1, SandboxFrame = 100, NumberOfMajorEmpires = 2 },
                    Settlements = new[] { new { Status = "City", OwnerEmpireIndex = 1 } },
                    Map = new { HexTilesIncluded = true, ExploredHexTiles = new[] { new { TileIndex = 5, VisibilityState = "ExploredFogged" } } },
                    Military = new
                    {
                        VisibleForeignSquadrons = new[]
                        {
                            new { OwnerEmpireIndex = 0, TileIndex = 5, OwnCondition = new { InAirfield = true } }
                        }
                    }
                });

                File.WriteAllText(Path.Combine(emptyRun, "match_manifest.json"), JsonSerializer.Serialize(new { Status = "Completed" }));

                using var svc = (IDisposable)Activator.CreateInstance(svcType, new object?[] { tempRoot, "http://127.0.0.1:18765" })!;
                var parityMethod = svcType.GetMethod("TryBuildParityReport")!;

                object?[] cleanArgs = { "run_clean", null, null, null, null, null, 0 };
                Assert((bool)parityMethod.Invoke(svc, cleanArgs)! && (int)cleanArgs[6]! == 200, "Clean parity must return 200.");
                string cleanJson = JsonSerializer.Serialize(cleanArgs[4]);
                Assert(!cleanJson.Contains("WorldSeed", StringComparison.OrdinalIgnoreCase) && !cleanJson.Contains("11223344", StringComparison.Ordinal),
                    $"Parity JSON must never emit WorldSeed: {cleanJson}");
                using (var doc = JsonDocument.Parse(cleanJson))
                {
                    var r = doc.RootElement;
                    Assert(r.GetProperty("overallPassed").GetBoolean() &&
                           r.GetProperty("turnsInspected").GetInt32() == 2 &&
                           r.GetProperty("turnsWithGodView").GetInt32() == 1 &&
                           r.GetProperty("turnsWithoutGodView").GetInt32() == 1 &&
                           r.GetProperty("seatsInspected").GetInt32() == 3 &&
                           r.GetProperty("fowViolationCount").GetInt32() == 0,
                        $"Clean counters mismatch: {cleanJson}");
                }

                object?[] dirtyArgs = { "run_dirty", null, null, null, null, null, 0 };
                Assert((bool)parityMethod.Invoke(svc, dirtyArgs)! && (int)dirtyArgs[6]! == 200, "Dirty parity must return 200.");
                string dirtyJson = JsonSerializer.Serialize(dirtyArgs[4]);
                using (var doc = JsonDocument.Parse(dirtyJson))
                {
                    var r = doc.RootElement;
                    Assert(!r.GetProperty("overallPassed").GetBoolean() &&
                           r.GetProperty("fowViolationCount").GetInt32() == 4 &&
                           dirtyJson.Contains("VisibleForeignSquadrons contains own seat E0", StringComparison.Ordinal) &&
                           dirtyJson.Contains("VisibleForeignSquadrons leaked non-null OwnCondition", StringComparison.Ordinal) &&
                           dirtyJson.Contains("VisibleForeignSquadrons squadron at tile #5 is not LiveVisible", StringComparison.Ordinal) &&
                           dirtyJson.Contains("SettlementOwnership", StringComparison.Ordinal),
                        $"Dirty parity must catch all 3 VisibleForeignSquadrons leaks + SettlementOwnership: {dirtyJson}");
                }

                object?[] emptyArgs = { "run_empty", null, null, null, null, null, 0 };
                Assert((bool)parityMethod.Invoke(svc, emptyArgs)! && (int)emptyArgs[6]! == 200, "Empty run parity must return 200.");
                using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(emptyArgs[4])))
                {
                    var r = doc.RootElement;
                    Assert(r.GetProperty("turnsInspected").GetInt32() == 0 &&
                           r.GetProperty("turnsWithGodView").GetInt32() == 0 &&
                           r.GetProperty("turnsWithoutGodView").GetInt32() == 0 &&
                           r.GetProperty("seatsInspected").GetInt32() == 0,
                        "Empty run parity must emit zeroed GodView/seat counters.");
                }
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        });

        // R30-7 (P2-1 Platform): ResearchExport tie-aware standard competition ranking (1,1,3) & no Seat-0 tie bias
        run("R30-7 (P2-1): ResearchExport uses standard competition ranking (1,1,3) and awards winner only when sole rank 1", () =>
        {
            var webAsm = LoadWebDashboardAssembly();
            var svcType = webAsm.GetType("HumankindArena.WebDashboard.LiveTelemetryService")!;
            string tempRoot = Path.Combine(Path.GetTempPath(), "hk_r30_tie_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tempRoot);
            try
            {
                void WriteRun(string name, (int Seat, string Model, double Fame)[] rows)
                {
                    string dir = Path.Combine(tempRoot, name);
                    Directory.CreateDirectory(dir);
                    var overrides = rows.ToDictionary(x => x.Seat.ToString(CultureInfo.InvariantCulture), x => (object)new { Model = x.Model });
                    File.WriteAllText(Path.Combine(dir, "match_manifest.json"), JsonSerializer.Serialize(new
                    {
                        Status = "Completed", GameId = "g-tie", LoadId = "l-" + name,
                        FirstRecordedTurn = 1, LastRecordedTurn = 20, NumberOfMajorEmpires = rows.Length,
                        RedactedConfig = new
                        {
                            MaxTurns = 20, PlayerSeats = rows.Select(x => x.Seat).ToArray(),
                            DefaultModelProfile = new { Model = rows[0].Model },
                            EmpireModelOverrides = overrides
                        }
                    }));
                    File.WriteAllText(Path.Combine(dir, "turn_metrics.jsonl"), JsonSerializer.Serialize(new
                    {
                        Turn = 20,
                        Empires = rows.Select(x => new { EmpireIndex = x.Seat, Fame = x.Fame, EraIndex = 2 }).ToArray()
                    }) + "\n");
                }

                // Exact tie for 1st (E0=500, E1=500, E2=300) -> ranks 1, 1, 3; NO seat winner; run.winner == null; model wins == 0!
                WriteRun("run_top_tie", new[] { (0, "m-alpha", 500.0), (1, "m-beta", 500.0000004), (2, "m-gamma", 300.0) });
                // Tie for 2nd (E0=600, E1=400, E2=400, E3=200) -> ranks 1, 2, 2, 4; sole E0 wins!
                WriteRun("run_mid_tie", new[] { (0, "m-alpha", 600.0), (1, "m-beta", 400.0), (2, "m-gamma", 400.0), (3, "m-delta", 200.0) });

                using var svc = (IDisposable)Activator.CreateInstance(svcType, new object?[] { tempRoot, "http://127.0.0.1:18765" })!;
                var cmpMethod = svcType.GetMethod("TryBuildRunsComparison")!;

                object?[] args = { "run_top_tie,run_mid_tie", null, null, 0 };
                Assert((bool)cmpMethod.Invoke(svc, args)! && (int)args[3]! == 200, "Compare must return 200.");
                string json = JsonSerializer.Serialize(args[1]);
                using var doc = JsonDocument.Parse(json);
                var runs = doc.RootElement.GetProperty("runs");

                var topTie = runs[0];
                Assert(topTie.GetProperty("winner").ValueKind == JsonValueKind.Null,
                    $"Exact 1st-place Fame tie must not crown a Seat-0 winner: {json}");
                var topSeats = topTie.GetProperty("seats");
                Assert(topSeats[0].GetProperty("rank").GetInt32() == 1 && !topSeats[0].GetProperty("winner").GetBoolean() &&
                       topSeats[1].GetProperty("rank").GetInt32() == 1 && !topSeats[1].GetProperty("winner").GetBoolean() &&
                       topSeats[2].GetProperty("rank").GetInt32() == 3 && !topSeats[2].GetProperty("winner").GetBoolean(),
                    $"Top-tie must assign competition ranks (1,1,3) with winner=false for all seats: {json}");
                foreach (var m in topTie.GetProperty("models").EnumerateArray())
                    Assert(m.GetProperty("wins").GetInt32() == 0, $"Tied top models must have wins=0: {json}");

                var midTie = runs[1];
                Assert(midTie.GetProperty("winner").GetProperty("empireIndex").GetInt32() == 0,
                    $"Sole 1st-place seat must remain winner when 2nd place is tied: {json}");
                var midSeats = midTie.GetProperty("seats");
                Assert(midSeats[0].GetProperty("rank").GetInt32() == 1 && midSeats[0].GetProperty("winner").GetBoolean() &&
                       midSeats[1].GetProperty("rank").GetInt32() == 2 && !midSeats[1].GetProperty("winner").GetBoolean() &&
                       midSeats[2].GetProperty("rank").GetInt32() == 2 && !midSeats[2].GetProperty("winner").GetBoolean() &&
                       midSeats[3].GetProperty("rank").GetInt32() == 4 && !midSeats[3].GetProperty("winner").GetBoolean(),
                    $"Mid-tie must assign competition ranks (1,2,2,4) with E0 winner=true: {json}");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        });

        // R30-8 (Hygiene & Caps): All R30 touched/added C# files <= 980 lines, LiveUnitPanel shrunk, zero LocalEmpire/secrets
        run("R30-8 (Hygiene & Caps): All R30 C# files <= 980 lines, LiveUnitPanel <= 100 lines, zero LocalEmpire/secrets", () =>
        {
            string root = FindRepoRoot();
            var forbiddenSecret = new Regex(@"(?<![A-Za-z0-9_])" + "s" + "k" + @"-[A-Za-z0-9]{10,}", RegexOptions.Compiled);
            string[] r30CsFiles =
            {
                "src/HumankindArena.Orchestrator/Tools/LiveUnitPanel.cs",
                "src/HumankindArena.Orchestrator/Tools/LiveEmpirePreviewPanel.cs",
                "src/HumankindArena.Orchestrator/Tools/LiveEmpirePreviewPanel.Extended.cs",
                "src/HumankindArena.Orchestrator/Tools/Catalog/InspectionAndMetaToolDefs.cs",
                "src/HumankindArena.Orchestrator/Tools/Queues/CityQueueWonderPlacement.cs",
                "src/HumankindArena.Orchestrator/Scenarios/PreparationOrder.cs",
                "src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.ActionAuditExport.cs",
                "src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.ParityInspector.cs",
                "src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.ResearchExport.cs",
                "src/HumankindArena.Orchestrator/Tests/Round30OrchestratorAndPlatform20Tests.cs"
            };
            foreach (string rel in r30CsFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing R30 file: {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines <= 980, $"Line cap exceeded for {rel}: {lines} > 980.");
                string raw = File.ReadAllText(full);
                Assert(!forbiddenSecret.IsMatch(raw), $"{rel} must not contain secret-prefix tokens.");
                if (!rel.EndsWith("Tests.cs", StringComparison.Ordinal))
                    Assert(!raw.Contains("LocalEmpire", StringComparison.Ordinal), $"{rel} must not reference LocalEmpire.");
            }
            int liveUnitLines = File.ReadAllLines(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "LiveUnitPanel.cs")).Length;
            Assert(liveUnitLines <= 100, $"LiveUnitPanel.cs should shrink to <= 100 lines after delegation (got {liveUnitLines}).");
        });
    }
}
