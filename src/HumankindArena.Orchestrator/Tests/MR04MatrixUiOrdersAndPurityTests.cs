using System.Text;
using System.Text.Json;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR04 Gamma verification suite:
/// 1) RouteProofMatrix-411.{csv,json} reconciliation (148 Orders + 73 Requests = 221 BridgeDirect,
///    zero MR03-Blueprint placeholders, notes[1] sync, exact 38/38 R42 UI-only order dispositions)
/// 2) PlayerViewBoundary*.cs partial-class split line-count hygiene (&lt;= 600 lines per file)
/// 3) PlayerGiftOrders float32 ULP precision comment accuracy &amp; unchanged runtime guard
/// 4) ResourceLedger cross-TFM finiteness helper (zero float.IsFinite)
/// 5) manuals/00..06 line-length cap (&lt;= 807 chars) &amp; manuals/06 MR04 protocol sync
/// </summary>
public static class MR04MatrixUiOrdersAndPurityTests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindArena.sln")) ||
                    Directory.Exists(Path.Combine(dir.FullName, "docs")))
                {
                    if (File.Exists(Path.Combine(dir.FullName, "docs", "RouteProofMatrix-411.csv")))
                        return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root containing docs/RouteProofMatrix-411.csv.");
        }

        static List<string> ParseCsvLine(string line)
        {
            var fields = new List<string>();
            var sb = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else sb.Append(ch);
                }
                else if (ch == '"') inQuotes = true;
                else if (ch == ',') { fields.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(ch);
            }
            Assert(!inQuotes, $"Unterminated CSV quote: {line}");
            fields.Add(sb.ToString());
            return fields;
        }

        static List<Dictionary<string, string>> LoadMatrixRows(string csvPath)
        {
            var lines = File.ReadAllLines(csvPath, Encoding.UTF8)
                .Where(l => !string.IsNullOrEmpty(l))
                .ToList();
            Assert(lines.Count == 412, $"Expected 1 header + 411 data rows, found {lines.Count} lines.");
            var header = ParseCsvLine(lines[0]);
            var rows = new List<Dictionary<string, string>>(411);
            for (int i = 1; i < lines.Count; i++)
            {
                var cols = ParseCsvLine(lines[i]);
                Assert(cols.Count == header.Count, $"CSV row {i} has {cols.Count} columns, expected {header.Count}.");
                var row = new Dictionary<string, string>(header.Count, StringComparer.Ordinal);
                for (int c = 0; c < header.Count; c++)
                    row[header[c]] = cols[c];
                rows.Add(row);
            }
            return rows;
        }

        run("MR04-Gamma-1: RouteProofMatrix-411 notes[1] matches live 148 Orders + 73 Requests = 221 BridgeDirect with zero MR03-Blueprint placeholders", () =>
        {
            string root = FindRepoRoot();
            string csvPath = Path.Combine(root, "docs", "RouteProofMatrix-411.csv");
            string jsonPath = Path.Combine(root, "docs", "RouteProofMatrix-411.json");
            var rows = LoadMatrixRows(csvPath);

            int bdOrders = rows.Count(r => r["Classification"] == "BridgeDirect" && r["Type"] == "Order");
            int bdRequests = rows.Count(r => r["Classification"] == "BridgeDirect" && r["Type"] == "Request");
            int bdTotal = bdOrders + bdRequests;
            Assert(bdOrders == 148 && bdRequests == 73 && bdTotal == 221,
                $"Expected 148/73/221 BridgeDirect counts, found {bdOrders}/{bdRequests}/{bdTotal}.");

            int distinctFow = rows.Where(r => r["Classification"] == "BridgeDirect")
                .Select(r => r["FowGuard"])
                .Distinct(StringComparer.Ordinal)
                .Count();
            Assert(distinctFow == 221, $"Expected 221 distinct BridgeDirect FowGuards, found {distinctFow}.");

            Assert(!File.ReadAllText(csvPath, Encoding.UTF8).Contains("MR03-Blueprint", StringComparison.Ordinal),
                "RouteProofMatrix-411.csv must contain zero MR03-Blueprint tags.");

            var byClass = rows.ToDictionary(r => r["NativeClass"], StringComparer.Ordinal);
            string[] wiredMr03 =
            {
                "RequestAllTechnologies", "RequestConstructibleEffectEvaluation",
                "RequestDiplomaticAbility", "RequestNarrativeEventLocalizedStringParameters",
                "RequestSimulationEventEffectsEvaluation", "RequestStatusInfosEffectsPreview",
                "RequestUnlockEmpireBonusEffectEvaluation"
            };
            foreach (string req in wiredMr03)
            {
                var r = byClass[req];
                Assert(r["Classification"] == "BridgeDirect" &&
                       r["HasBridgeConstructor"] == "True" &&
                       r["DirectOrIndirectTool"].Contains("Mr03NativeExtrasPreviews.cs", StringComparison.Ordinal) &&
                       r["ReceiptVerifier"].Contains("NativeExtrasChecks.Mr03.cs", StringComparison.Ordinal),
                    $"Wired MR03 request '{req}' must cite Mr03NativeExtrasPreviews.cs and NativeExtrasChecks.Mr03.cs.");
            }
            Assert(byClass["RequestAllTechnologies"]["DirectOrIndirectTool"].Contains("BridgeHttpServer.Workers.cs", StringComparison.Ordinal) &&
                   byClass["RequestAllTechnologies"]["DirectOrIndirectTool"].Contains("/tech-tree", StringComparison.Ordinal),
                "RequestAllTechnologies must cite BridgeHttpServer.Workers.cs /tech-tree route.");

            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath, Encoding.UTF8));
            var jsonRoot = doc.RootElement;
            Assert(jsonRoot.GetProperty("bridgeDirectCount").GetInt32() == bdTotal &&
                   jsonRoot.GetProperty("bridgeDirectDistinctFowGuards").GetInt32() == distinctFow,
                "JSON BridgeDirect totals must match CSV.");

            var byType = jsonRoot.GetProperty("countsByTypeAndClassification");
            Assert(byType.GetProperty("Order").GetProperty("BridgeDirect").GetInt32() == bdOrders &&
                   byType.GetProperty("Request").GetProperty("BridgeDirect").GetInt32() == bdRequests,
                "JSON countsByTypeAndClassification BridgeDirect counts must match CSV.");

            string notes1 = jsonRoot.GetProperty("notes")[1].GetString() ?? "";
            Assert(notes1.Contains($"{bdTotal} BridgeDirect", StringComparison.Ordinal) &&
                   notes1.Contains($"{bdOrders} Orders + {bdRequests} Requests", StringComparison.Ordinal) &&
                   !notes1.Contains("214", StringComparison.Ordinal) &&
                   !notes1.Contains("66 Requests", StringComparison.Ordinal),
                $"JSON notes[1] out of sync: '{notes1}'.");
        });

        run("MR04-Gamma-2: All 38/38 R42 non-editor UI-only orders carry exact MR04 §2.4 dispositions in CSV and JSON", () =>
        {
            string root = FindRepoRoot();
            var rows = LoadMatrixRows(Path.Combine(root, "docs", "RouteProofMatrix-411.csv"));
            var byClass = rows.ToDictionary(r => r["NativeClass"], StringComparer.Ordinal);
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "docs", "RouteProofMatrix-411.json"), Encoding.UTF8));

            var ui38Rows = rows
                .Where(r => r["Type"] == "Order" &&
                            r["Classification"] is not ("BridgeDirect" or "EditorOnly" or "NoUiInternalOrAi"))
                .ToList();
            Assert(ui38Rows.Count == 38, $"Expected 38 R42 non-editor UI-only orders, found {ui38Rows.Count}.");

            var dispositionsJson = doc.RootElement.GetProperty("mr04UiOnlyOrderDispositions");
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var prop in dispositionsJson.EnumerateObject())
                map[prop.Name] = prop.Value.GetProperty("mr04Disposition").GetString() ?? "";

            Assert(map.Count == 38 && ui38Rows.All(r => map.ContainsKey(r["NativeClass"])),
                "JSON mr04UiOnlyOrderDispositions must match all 38/38 CSV UI-only orders 1:1.");

            var counts = map.Values.GroupBy(v => v, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            Assert(counts.GetValueOrDefault("ZeroRenderBattleAckShim") == 5 &&
                   counts.GetValueOrDefault("SkippedUse138") == 1 &&
                   counts.GetValueOrDefault("VerifiedNoOp") == 3 &&
                   counts.GetValueOrDefault("ExcludedPreferExplicitOrder") == 1 &&
                   counts.GetValueOrDefault("UnflaggedCheatBlocked") == 2 &&
                   counts.GetValueOrDefault("ManualBattleExcluded") == 1 &&
                   counts.GetValueOrDefault("LifecycleOrHostOrSettings") == 6 &&
                   counts.GetValueOrDefault("GodOrDebugCheat") == 19,
                "MR04 §2.4 disposition breakdown must be 5+1+3+1+2+(1+6+19)=38.");

            foreach (string cls in new[]
            {
                "OrderBattleEndUnstack", "OrderBattleUnstackAcknowledge",
                "OrderBattleDeploymentAcknowledge", "OrderBattleRoundAcknowledge",
                "OrderBattleUnitActionClientAcknowledge"
            })
            {
                Assert(map[cls] == "ZeroRenderBattleAckShim" &&
                       byClass[cls]["IlEvidenceNote"].Contains("ZeroRenderBattleAckShim", StringComparison.Ordinal),
                    $"Order '{cls}' must be tagged ZeroRenderBattleAckShim.");
            }
            Assert(map["OrderBattleUnitActionAcknowledge"] == "SkippedUse138" &&
                   byClass["OrderBattleUnitActionAcknowledge"]["IlEvidenceNote"].Contains("SkippedUse138", StringComparison.Ordinal),
                "OrderBattleUnitActionAcknowledge (152) must be tagged SkippedUse138.");
            Assert(byClass["OrderBattleResultAcknowledge"]["IlEvidenceNote"].Contains("ResultAcknowledge(17)", StringComparison.Ordinal) &&
                   byClass["OrderBattleUnitActionServerAcknowledge"]["Classification"] == "NoUiInternalOrAi" &&
                   byClass["OrderBattleUnitActionServerAcknowledge"]["IlEvidenceNote"].Contains("Never shim-emitted", StringComparison.Ordinal),
                "Cross-references for Id=137 (state 17 lock) and Id=154 (never shim-emitted) must be present.");

            foreach (string noop in new[]
            {
                "OrderAcknowledgeTransactions", "OrderChangeNotificationFlags", "OrderEmpireLockedByMandatories"
            })
                Assert(map[noop] == "VerifiedNoOp", $"Order '{noop}' must be VerifiedNoOp.");

            Assert(map["OrderDeclareAnyWar"] == "ExcludedPreferExplicitOrder",
                "OrderDeclareAnyWar (179) must be ExcludedPreferExplicitOrder.");

            foreach (string cheat in new[] { "OrderCompleteConstructionAt", "OrderForceDistrictAffinity" })
            {
                Assert(map[cheat] == "UnflaggedCheatBlocked" &&
                       byClass[cheat]["Classification"] == "GodOrDebugCheat",
                    $"Unflagged cheat '{cheat}' must stay permanently blocked as GodOrDebugCheat.");
            }
        });

        run("MR04-Gamma-3: PlayerViewBoundary partial split keeps all files <= 600 lines", () =>
        {
            string root = FindRepoRoot();
            string orchDir = Path.Combine(root, "src", "HumankindArena.Orchestrator");
            var files = Directory.GetFiles(orchDir, "PlayerViewBoundary*.cs");
            Assert(files.Length >= 2, $"Expected PlayerViewBoundary split into >=2 partial files, found {files.Length}.");
            foreach (string file in files)
            {
                int lines = File.ReadAllLines(file).Length;
                Assert(lines > 0 && lines <= 600, $"{Path.GetFileName(file)} has {lines} lines (cap 600).");
                string text = File.ReadAllText(file, Encoding.UTF8);
                Assert(text.Contains("internal static partial class PlayerViewBoundary", StringComparison.Ordinal),
                    $"{Path.GetFileName(file)} must declare internal static partial class PlayerViewBoundary.");
            }
        });

        run("MR04-Gamma-4: PlayerGiftOrders float32 ULP comment is accurate with intact guard and ResourceLedger avoids float.IsFinite", () =>
        {
            string root = FindRepoRoot();
            string giftSrc = File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "PlayerGiftOrders.cs"),
                Encoding.UTF8);
            Assert(giftSrc.Contains("NOT contiguous milli-unit precision", StringComparison.Ordinal) &&
                   giftSrc.Contains("16,777.214", StringComparison.Ordinal) &&
                   giftSrc.Contains("MaxExactSingleWireGiftAmount = 16_777.216m;", StringComparison.Ordinal) &&
                   giftSrc.Contains("wireUnpacked!=value.Raw", StringComparison.Ordinal) &&
                   !giftSrc.Contains("Exact milli-unit round-trip holds up to", StringComparison.Ordinal),
                "PlayerGiftOrders.cs must carry the accurate float32 ULP comment and retain the exact runtime guard.");

            string ledgerSrc = File.ReadAllText(
                Path.Combine(root, "src", "PlayerScope", "PlayerRules", "ResourceLedger.cs"),
                Encoding.UTF8);
            Assert(!ledgerSrc.Contains("float.IsFinite", StringComparison.Ordinal) &&
                   ledgerSrc.Contains("!(float.IsNaN(x) || float.IsInfinity(x))", StringComparison.Ordinal),
                "ResourceLedger.cs must avoid float.IsFinite and use !(float.IsNaN(x) || float.IsInfinity(x)) for net472/net8.0 hygiene.");
        });

        run("MR04-Gamma-5: manuals/00..06 all stay <= 807 chars per line and manuals/06 reflects MR04 protocol updates", () =>
        {
            string root = FindRepoRoot();
            string manualsDir = Path.Combine(root, "manuals");
            for (int i = 0; i <= 6; i++)
            {
                var matches = Directory.GetFiles(manualsDir, $"0{i}_*.md");
                Assert(matches.Length == 1, $"Expected exactly one manual file matching 0{i}_*.md.");
                string[] lines = File.ReadAllLines(matches[0], Encoding.UTF8);
                for (int ln = 0; ln < lines.Length; ln++)
                {
                    Assert(lines[ln].Length <= 807,
                        $"{Path.GetFileName(matches[0])}:{ln + 1} is {lines[ln].Length} chars (max 807).");
                }
            }

            string m06 = File.ReadAllText(
                Path.Combine(manualsDir, "06_action_tools_and_protocol_reference.md"),
                Encoding.UTF8);
            Assert(m06.Contains("/api/v1/empires/{id}/tech-tree", StringComparison.Ordinal) &&
                   m06.Contains("tech-tree.json", StringComparison.Ordinal) &&
                   m06.Contains("view.Research", StringComparison.Ordinal) &&
                   m06.Contains("AirportSpawnSites (0)", StringComparison.Ordinal) &&
                   m06.Contains("ZeroRenderBattleAckShim", StringComparison.Ordinal) &&
                   m06.Contains("BattleAckShim", StringComparison.Ordinal),
                "manuals/06 must document live+offline tech-tree fallback, AirportSpawnSites (0), and ZeroRenderBattleAckShim/BattleAckShim diagnostics.");
        });
    }
}
