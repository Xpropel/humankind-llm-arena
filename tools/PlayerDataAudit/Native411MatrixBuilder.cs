using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

internal static partial class Native411MatrixBuilder
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly Regex PascalTokenRegex = new(@"[A-Z]+(?=[A-Z][a-z]|\d|$)|[A-Z][a-z]*|\d+", RegexOptions.Compiled);
    private static readonly Regex NewCtorRegex = new(@"\bnew\s+(?:[\w.]+\.)?([A-Za-z_]\w*)\b", RegexOptions.Compiled);

    private sealed class RouteRecord
    {
        public string[] BugIds = Array.Empty<string>();
        public string DirectOrIndirectTool = string.Empty;
        public string FowGuard = string.Empty;
        public bool HasBridgeConstructor;
        public bool HasEngineBug;
        public bool HasPlayerOrCursorEntry;
        public string IlEvidenceNote = string.Empty;
        public bool IsDlc6;
        public bool IsEditorOrder;
        public string NativeClass = string.Empty;
        public string NativeReviewScope = string.Empty;
        public string NativeValidation = string.Empty;
        public string OriginalClassification = string.Empty;
        public string OwnershipGuard = string.Empty;
        public string Reason = string.Empty;
        public string ReceiptVerifier = string.Empty;
        public string RouteType = string.Empty;
        public bool RuntimeDlc6CodeGated;
        public string? RuntimeDlc6Evidence;
        public string SeatGuard = string.Empty;
        public string StatusBucket = string.Empty;
        public int SystemId;
        public string SystemName = string.Empty;
    }

    public static int RunCli(string[] args)
    {
        string projectRoot = Path.GetFullPath(args[0]);
        string outJson = Path.Combine(projectRoot, "docs", "Native411RouteAnd13SystemMatrix.json");
        string outMd = Path.Combine(projectRoot, "docs", "Native411RouteAnd13SystemMatrix.md");
        bool outJsonExplicit = false;
        bool outMdExplicit = false;
        string? layeredJson = null;
        string? scanBridgeDll = null;
        string? scanGameDll = null;
        string? scanOutJson = null;
        string? archiveDir = null;
        bool strictLayered = false;
        bool checkOnly = false;

        for (int i = 2; i < args.Length; i++)
        {
            if (args[i] == "--check")
            {
                checkOnly = true;
            }
            else if (args[i] == "--out-json" && i + 1 < args.Length)
            {
                outJson = Path.GetFullPath(args[++i]);
                outJsonExplicit = true;
            }
            else if (args[i] == "--out-md" && i + 1 < args.Length)
            {
                outMd = Path.GetFullPath(args[++i]);
                outMdExplicit = true;
            }
            else if (args[i] == "--layered-json" && i + 1 < args.Length)
            {
                layeredJson = Path.GetFullPath(args[++i]);
            }
            else if (args[i] == "--scan-dlls" && i + 2 < args.Length)
            {
                scanBridgeDll = Path.GetFullPath(args[++i]);
                scanGameDll = Path.GetFullPath(args[++i]);
            }
            else if (args[i] == "--out-scan-json" && i + 1 < args.Length)
            {
                scanOutJson = Path.GetFullPath(args[++i]);
            }
            else if (args[i] == "--archive" && i + 1 < args.Length)
            {
                archiveDir = Path.GetFullPath(args[++i]);
            }
            else if (args[i] == "--strict-layered")
            {
                strictLayered = true;
            }
            else
            {
                Console.Error.WriteLine($"Unknown or incomplete option: {args[i]}");
                Console.Error.WriteLine("Usage: PlayerDataAudit <projectRoot> --build-411-matrix [--out-json <path>] [--out-md <path>] [--layered-json <path>] [--scan-dlls <bridgeDll> <gameDll> [--out-scan-json <path>] [--archive <dir>]] [--strict-layered] [--check]");
                return 2;
            }
        }

        try
        {
            if (scanBridgeDll != null || scanOutJson != null)
            {
                int scanRc = RunFourColumnScanCli(projectRoot, scanBridgeDll, scanGameDll, scanOutJson, archiveDir, checkOnly);
                if (scanRc != 0) return scanRc;
                if (layeredJson == null && !outJsonExplicit && !outMdExplicit) return 0;
            }
            if (layeredJson != null)
            {
                var (layeredText, layeredSummary, hasUnexpectedDrift) = BuildLayeredReport(projectRoot);
                byte[] layeredBytes = Utf8NoBom.GetBytes(layeredText);
                string layeredSha = Sha256HexLower(layeredBytes);
                if (checkOnly)
                {
                    bool layeredMatch = File.Exists(layeredJson) && File.ReadAllBytes(layeredJson).AsSpan().SequenceEqual(layeredBytes);
                    Console.WriteLine($"CHECK layeredMatch={layeredMatch} layeredSha256={layeredSha} drift={hasUnexpectedDrift} {layeredSummary}");
                    if (!layeredMatch || (strictLayered && hasUnexpectedDrift)) return 1;
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(layeredJson) ?? projectRoot);
                    File.WriteAllBytes(layeredJson, layeredBytes);
                    Console.WriteLine($"Wrote {layeredJson} (sha256={layeredSha})");
                    Console.WriteLine(layeredSummary);
                    if (strictLayered && hasUnexpectedDrift) return 1;
                }
                if (!outJsonExplicit && !outMdExplicit) return 0;
            }

            var (jsonText, mdText, totalsSummary) = Build(projectRoot);
            byte[] jsonBytes = Utf8NoBom.GetBytes(jsonText);
            byte[] mdBytes = Utf8NoBom.GetBytes(mdText);
            string jsonSha = Sha256HexLower(jsonBytes);
            string mdSha = Sha256HexLower(mdBytes);

            if (checkOnly)
            {
                bool jsonExists = File.Exists(outJson);
                bool mdExists = File.Exists(outMd);
                bool jsonMatch = jsonExists && File.ReadAllBytes(outJson).AsSpan().SequenceEqual(jsonBytes);
                bool mdMatch = mdExists && File.ReadAllBytes(outMd).AsSpan().SequenceEqual(mdBytes);
                Console.WriteLine($"CHECK jsonMatch={jsonMatch} jsonSha256={jsonSha} mdMatch={mdMatch} mdSha256={mdSha} {totalsSummary}");
                return (jsonMatch && mdMatch) ? 0 : 1;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(outJson) ?? projectRoot);
            Directory.CreateDirectory(Path.GetDirectoryName(outMd) ?? projectRoot);
            File.WriteAllBytes(outJson, jsonBytes);
            File.WriteAllBytes(outMd, mdBytes);
            Console.WriteLine($"Wrote {outJson} (sha256={jsonSha})");
            Console.WriteLine($"Wrote {outMd} (sha256={mdSha})");
            Console.WriteLine(totalsSummary);
            return 0;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException or FormatException)
        {
            Console.Error.WriteLine($"Build-411-matrix failed: {ex.Message}");
            return 1;
        }
    }

    private static (List<RouteRecord> Routes, string ProofSha, string NativeSha) LoadRoutes(string projectRoot)
    {
        string proofPath = Path.Combine(projectRoot, "docs", "RouteProofMatrix-411.csv");
        string nativePath = Path.Combine(projectRoot, "docs", "NativeRoutes-v0.6.17.csv");

        var (proofRows, nativeByClass) = LoadInputs(proofPath, nativePath);
        var allIsDlc6 = new HashSet<string>(Native411MatrixData.PreflightDlc6LiveCandidates, StringComparer.Ordinal);
        allIsDlc6.UnionWith(Native411MatrixData.ExtraDlc6Tagged);

        var routes = new List<RouteRecord>(proofRows.Count);
        foreach (var row in proofRows.OrderBy(r => r["NativeClass"].Trim(), StringComparer.Ordinal))
        {
            string nc = row["NativeClass"].Trim();
            string routeType = row["Type"].Trim();
            if (routeType != "Order" && routeType != "Request")
            {
                throw new InvalidDataException($"Unexpected Type '{routeType}' for {nc}");
            }

            string originalCls = row["Classification"].Trim();
            bool hasBridge = ParseBoolStrict(row["HasBridgeConstructor"].Trim(), "HasBridgeConstructor", nc);
            bool hasUiOrCursor = ParseBoolStrict(row["HasPlayerOrCursorEntry"].Trim(), "HasPlayerOrCursorEntry", nc);
            string toolDesc = row["DirectOrIndirectTool"].Trim();
            string nativeScope = nativeByClass[nc][AuditReportLabels.CatalogScope].Trim();
            string nativeValidation = row["NativeValidation"].Trim();

            var (statusBucket, reason) = ClassifyStatusBucket(nc, originalCls, hasBridge, toolDesc);
            int systemId = ClassifySystem13(nc);
            string systemName = Native411MatrixData.Systems[systemId];

            bool isEditor = nc.StartsWith("EditorOrder", StringComparison.Ordinal);
            bool isDlc6 = allIsDlc6.Contains(nc);
            string? runtimeEvidence = Native411MatrixData.RuntimeDlc6CodeGates.TryGetValue(nc, out string? ev) ? ev : null;
            bool runtimeDlc6Gated = runtimeEvidence != null;
            string[] bugIds = Native411MatrixData.RouteBugIds.TryGetValue(nc, out string[]? bids)
                ? (string[])bids.Clone()
                : Array.Empty<string>();

            routes.Add(new RouteRecord
            {
                BugIds = bugIds,
                DirectOrIndirectTool = toolDesc,
                FowGuard = row["FowGuard"].Trim(),
                HasBridgeConstructor = hasBridge,
                HasEngineBug = bugIds.Length > 0,
                HasPlayerOrCursorEntry = hasUiOrCursor,
                IlEvidenceNote = row["IlEvidenceNote"].Trim(),
                IsDlc6 = isDlc6,
                IsEditorOrder = isEditor,
                NativeClass = nc,
                NativeReviewScope = nativeScope,
                NativeValidation = nativeValidation,
                OriginalClassification = originalCls,
                OwnershipGuard = row["OwnershipGuard"].Trim(),
                Reason = reason,
                ReceiptVerifier = row["ReceiptVerifier"].Trim(),
                RouteType = routeType,
                RuntimeDlc6CodeGated = runtimeDlc6Gated,
                RuntimeDlc6Evidence = runtimeEvidence,
                SeatGuard = row["SeatGuard"].Trim(),
                StatusBucket = statusBucket,
                SystemId = systemId,
                SystemName = systemName,
            });
        }

        string nativeSha = Sha256HexLower(File.ReadAllBytes(nativePath));
        string proofSha = Sha256HexLower(File.ReadAllBytes(proofPath));
        return (routes, proofSha, nativeSha);
    }

    private static (string JsonText, string MdText, string Summary) Build(string projectRoot)
    {
        var (routes, proofSha, nativeSha) = LoadRoutes(projectRoot);

        int total = routes.Count;
        int orders = routes.Count(r => r.RouteType == "Order");
        int requests = routes.Count(r => r.RouteType == "Request");
        int editorOrders = routes.Count(r => r.IsEditorOrder);
        int uniqueClasses = routes.Select(r => r.NativeClass).Distinct(StringComparer.Ordinal).Count();
        int bridgeDirect = routes.Count(r => r.HasBridgeConstructor);
        int isDlc6Total = routes.Count(r => r.IsDlc6);
        int runtimeDlc6Total = routes.Count(r => r.RuntimeDlc6CodeGated);
        int bugTotal = routes.Count(r => r.HasEngineBug);

        var bucketCounts = Native411MatrixData.StatusBucketOrder
            .ToDictionary(b => b, b => routes.Count(r => r.StatusBucket == b), StringComparer.Ordinal);
        var systemCounts = Enumerable.Range(1, 13)
            .ToDictionary(id => Native411MatrixData.Systems[id], id => routes.Count(r => r.SystemId == id), StringComparer.Ordinal);
        var origCounts = routes.GroupBy(r => r.OriginalClassification, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        Require(total == 411, $"Expected 411 routes, got {total}");
        Require(orders == 313, $"Expected 313 Orders, got {orders}");
        Require(requests == 98, $"Expected 98 Requests, got {requests}");
        Require(editorOrders == 67, $"Expected 67 EditorOrder*, got {editorOrders}");
        Require(uniqueClasses == 411, $"Expected 411 unique NativeClass, got {uniqueClasses}");
        Require(bridgeDirect == 221, $"Expected 221 HasBridgeConstructor=True, got {bridgeDirect}");
        Require(bucketCounts.Values.Sum() == 411, "statusBucket sum != 411");
        Require(bucketCounts["engine-bug-blocked"] == 1, "Unexpected engine-bug-blocked count");
        Require(bucketCounts["automation-test-only"] == 1, "Unexpected automation-test-only count");
        Require(bucketCounts["dev-cheat-debug-excluded"] == 96, "Unexpected dev-cheat-debug-excluded count");
        Require(bucketCounts["dlc6-gated"] == 9, "Unexpected dlc6-gated count");
        Require(bucketCounts["player-wired"] == 212, "Unexpected player-wired count");
        Require(bucketCounts["system-internal-or-passive"] == 92, "Unexpected system-internal-or-passive count");
        Require(systemCounts.Values.Sum() == 411, "system13 sum != 411");
        Require(systemCounts.Values.All(c => c > 0), "Expected 13 non-empty systems");
        Require(isDlc6Total == 15, $"Expected 15 isDlc6 rows, got {isDlc6Total}");
        Require(runtimeDlc6Total == 13, $"Expected 13 runtimeDlc6CodeGated rows, got {runtimeDlc6Total}");
        Require(bugTotal == 4, $"Expected 4 bug-tagged rows, got {bugTotal}");

        var matrix = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["bugTaggedRoutes"] = routes.Where(r => r.HasEngineBug).Select(r => (object?)new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["bugIds"] = r.BugIds.Select(b => (object?)b).ToList(),
                ["nativeClass"] = r.NativeClass,
                ["statusBucket"] = r.StatusBucket,
            }).ToList(),
            ["countsByOriginalClassification"] = origCounts.ToDictionary(kv => kv.Key, kv => (object?)kv.Value, StringComparer.Ordinal),
            ["countsByStatusBucket"] = bucketCounts.ToDictionary(kv => kv.Key, kv => (object?)kv.Value, StringComparer.Ordinal),
            ["countsBySystem13"] = systemCounts.ToDictionary(kv => kv.Key, kv => (object?)kv.Value, StringComparer.Ordinal),
            ["dlc6TaggedRoutes"] = routes.Where(r => r.IsDlc6).Select(r => (object?)r.NativeClass).ToList(),
            ["generatedBy"] = Native411MatrixData.GeneratedBy,
            ["routes"] = routes.Select(r => (object?)new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["bugIds"] = r.BugIds.Select(b => (object?)b).ToList(),
                ["directOrIndirectTool"] = r.DirectOrIndirectTool,
                ["hasBridgeConstructor"] = r.HasBridgeConstructor,
                ["hasEngineBug"] = r.HasEngineBug,
                ["hasPlayerOrCursorEntry"] = r.HasPlayerOrCursorEntry,
                ["isDlc6"] = r.IsDlc6,
                ["isEditorOrder"] = r.IsEditorOrder,
                ["nativeClass"] = r.NativeClass,
                ["nativeReviewScope"] = r.NativeReviewScope,
                ["nativeValidation"] = r.NativeValidation,
                ["originalClassification"] = r.OriginalClassification,
                ["reason"] = r.Reason,
                ["routeType"] = r.RouteType,
                ["runtimeDlc6CodeGated"] = r.RuntimeDlc6CodeGated,
                ["runtimeDlc6Evidence"] = r.RuntimeDlc6Evidence,
                ["statusBucket"] = r.StatusBucket,
                ["systemId"] = r.SystemId,
                ["systemName"] = r.SystemName,
            }).ToList(),
            ["runtimeDlc6CodeGatedRoutes"] = routes.Where(r => r.RuntimeDlc6CodeGated).Select(r => (object?)r.NativeClass).ToList(),
            ["schemaVersion"] = Native411MatrixData.SchemaVersion,
            ["sources"] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["nativeRoutesCsv"] = "docs/NativeRoutes-v0.6.17.csv",
                ["nativeRoutesSha256"] = nativeSha,
                ["routeProofMatrixCsv"] = "docs/RouteProofMatrix-411.csv",
                ["routeProofMatrixSha256"] = proofSha,
            },
            ["statusBucketContract"] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["dlc6GatedNote"] = "Strict HasBridgeConstructor==True on MR27 §1.2 10-route DLC6 list yields 9 dlc6-gated and 212 player-wired (221-9). StealthDetectionAtRequest has HasBridgeConstructor==False (NoUiInternalOrAi / EffectMapper internal query) so it stays truthfully in system-internal-or-passive with isDlc6=true. Total isDlc6=15.",
                ["precedenceOrder"] = Native411MatrixData.StatusBucketOrder.Select(b => (object?)b).ToList(),
                ["runtimeDlc6Note"] = "Orthogonal runtimeDlc6CodeGated marks the 13 BridgeDirect routes with an explicit ConsulateFacts.Expansion() or ExpansionActive check in src/HumankindLLMBridge/Orders/*.cs. OrderGoToAnd{WatchCity,ManipulateCity,DisruptDistrict,ExploitDistrict} and RequestManipulatedStatusEffects rely indirectly on DLC6 espionage state without a direct ConsulateFacts.Expansion() call at their constructor sites.",
            },
            ["system13Definitions"] = Enumerable.Range(1, 13).Select(id => (object?)new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["count"] = systemCounts[Native411MatrixData.Systems[id]],
                ["id"] = id,
                ["name"] = Native411MatrixData.Systems[id],
            }).ToList(),
            ["totals"] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["bridgeDirect"] = bridgeDirect,
                ["editorOrders"] = editorOrders,
                ["hasEngineBugTotal"] = bugTotal,
                ["isDlc6Total"] = isDlc6Total,
                ["nonBridgeDirect"] = total - bridgeDirect,
                ["orders"] = orders,
                ["requests"] = requests,
                ["runtimeDlc6CodeGatedTotal"] = runtimeDlc6Total,
                ["totalRoutes"] = total,
                ["unclassified"] = 0,
                ["uniqueNativeClasses"] = uniqueClasses,
            },
        };

        var sb = new StringBuilder(384 * 1024);
        WriteCanonicalJson(matrix, sb, 0);
        sb.Append('\n');
        string md = RenderMarkdown(routes, bucketCounts, proofSha, nativeSha, total, orders, requests, editorOrders, bridgeDirect, isDlc6Total, runtimeDlc6Total, bugTotal);
        string summary = $"total={total} orders={orders} requests={requests} editorOrders={editorOrders} bridgeDirect={bridgeDirect} isDlc6={isDlc6Total} runtimeDlc6={runtimeDlc6Total} bugs={bugTotal}";
        return (sb.ToString(), md, summary);
    }

    private static string RenderMarkdown(
        List<RouteRecord> routes,
        Dictionary<string, int> bucketCounts,
        string proofSha,
        string nativeSha,
        int total,
        int orders,
        int requests,
        int editorOrders,
        int bridgeDirect,
        int isDlc6Total,
        int runtimeDlc6Total,
        int bugTotal)
    {
        var lines = new List<string>
        {
            "# Native 411-Route × 13-System Matrix (`v0.6.20-MR27`)",
            "",
            "Generated deterministically by `Native411MatrixBuilder.cs` (legacy Build-Native411Matrix) from:",
            $"- `docs/RouteProofMatrix-411.csv` (SHA-256: `{proofSha}`)",
            $"- `docs/NativeRoutes-v0.6.17.csv` (SHA-256: `{nativeSha}`)",
            "",
            "## 1. Exact Totals",
            "",
            "| Metric | Count |",
            "|---|---:|",
            $"| Total unique native routes | {total} |",
            $"| Orders (`Type == Order`) | {orders} |",
            $"| Requests (`Type == Request`) | {requests} |",
            $"| `EditorOrder*` prefix | {editorOrders} |",
            $"| `HasBridgeConstructor == True` (`BridgeDirect`) | {bridgeDirect} |",
            $"| `HasBridgeConstructor == False` | {total - bridgeDirect} |",
            "| Unclassified routes | 0 |",
            $"| Orthogonal `isDlc6 == true` | {isDlc6Total} |",
            $"| Orthogonal `runtimeDlc6CodeGated == true` | {runtimeDlc6Total} |",
            $"| Bug-tagged routes (`hasEngineBug == true`) | {bugTotal} |",
            "",
            "## 2. Mutually-Exclusive `statusBucket` Breakdown (Sum = 411)",
            "",
            "| Priority | `statusBucket` | Count | Orders | Requests | Key Rule |",
            "|---:|---|---:|---:|---:|---|",
        };

        var bucketRules = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["engine-bug-blocked"] = "`OrderClearBoughtResourceAccesses` (Bug **B2** 32-bit shift bug).",
            ["automation-test-only"] = "`OrderInstantChangeFaction` (automation test only).",
            ["dev-cheat-debug-excluded"] = "`EditorOnly` (67) + `GodOrDebugCheat` (23) + `ArenaPolicyExcluded` (1) + `SessionOrHostOnly` (2) + `FoWUnsafeUnwired` (1) + debug-overlay `OrderCancelEmpireWideConstruction` & `OrderStartCrisisVote` (2).",
            ["dlc6-gated"] = "Strict `HasBridgeConstructor == True` on MR27 §1.2 10-route DLC6 list (9 live rows; `StealthDetectionAtRequest` is `NoUiInternalOrAi` with `HasBridgeConstructor == False`).",
            ["player-wired"] = "Remaining `BridgeDirect` routes (`221 - 9 = 212`, incl. guarded `B1`, `B5`, `B12`).",
            ["system-internal-or-passive"] = "Remaining `NoUiInternalOrAi`, `PresentationAck` (11), `UnwiredClientUtility` (5), `IndirectOrWrapper` (1, `OrderDeclareAnyWar`), incl. `StealthDetectionAtRequest` (`isDlc6=true`).",
        };

        for (int i = 0; i < Native411MatrixData.StatusBucketOrder.Length; i++)
        {
            string bname = Native411MatrixData.StatusBucketOrder[i];
            int bOrders = routes.Count(r => r.StatusBucket == bname && r.RouteType == "Order");
            int bReqs = routes.Count(r => r.StatusBucket == bname && r.RouteType == "Request");
            lines.Add($"| {i + 1} | `{bname}` | {bucketCounts[bname]} | {bOrders} | {bReqs} | {bucketRules[bname]} |");
        }
        lines.Add($"| **Σ** | **Total** | **{bucketCounts.Values.Sum()}** | **{orders}** | **{requests}** | **Zero overlap, zero unclassified** |");
        lines.Add("");

        lines.Add("## 3. Mutually-Exclusive 13 Game Systems Breakdown (Sum = 411)");
        lines.Add("");
        lines.Add("| # | System | Total | Orders | Requests | `player-wired` | `dlc6-gated` | `dev-cheat-debug-excluded` | `system-internal-or-passive` | Other |");
        lines.Add("|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|");
        for (int sid = 1; sid <= 13; sid++)
        {
            string sname = Native411MatrixData.Systems[sid];
            var srows = routes.Where(r => r.SystemId == sid).ToList();
            int sOrd = srows.Count(r => r.RouteType == "Order");
            int sReq = srows.Count(r => r.RouteType == "Request");
            int sPw = srows.Count(r => r.StatusBucket == "player-wired");
            int sD6 = srows.Count(r => r.StatusBucket == "dlc6-gated");
            int sDev = srows.Count(r => r.StatusBucket == "dev-cheat-debug-excluded");
            int sSys = srows.Count(r => r.StatusBucket == "system-internal-or-passive");
            int sOth = srows.Count - (sPw + sD6 + sDev + sSys);
            lines.Add($"| {sid} | {sname} | {srows.Count} | {sOrd} | {sReq} | {sPw} | {sD6} | {sDev} | {sSys} | {sOth} |");
        }
        lines.Add(
            $"| **Σ** | **Total** | **{total}** | **{orders}** | **{requests}** | " +
            $"**{bucketCounts["player-wired"]}** | **{bucketCounts["dlc6-gated"]}** | " +
            $"**{bucketCounts["dev-cheat-debug-excluded"]}** | **{bucketCounts["system-internal-or-passive"]}** | " +
            $"**{bucketCounts["engine-bug-blocked"] + bucketCounts["automation-test-only"]}** |");
        lines.Add("");

        lines.Add("## 4. Bug-Tagged Routes (`B1`, `B2`, `B5`, `B12`)");
        lines.Add("");
        lines.Add("| `NativeClass` | `bugIds` | `statusBucket` | System | Note |");
        lines.Add("|---|---|---|---|---|");
        foreach (var r in routes.Where(x => x.HasEngineBug))
        {
            lines.Add($"| `{r.NativeClass}` | `{string.Join(", ", r.BugIds)}` | `{r.StatusBucket}` | {r.SystemId}. {r.SystemName} | {r.Reason} |");
        }
        lines.Add("");

        lines.Add("## 5. DLC6-Tagged Routes (`isDlc6 = 15`, `dlc6-gated = 9`)");
        lines.Add("");
        lines.Add("`StealthDetectionAtRequest` is flagged `isDlc6 = true` from MR27 §1.2, and sits truthfully in ");
        lines.Add("`system-internal-or-passive` because `RouteProofMatrix-411.csv` marks `HasBridgeConstructor = False` ");
        lines.Add("(`NoUiInternalOrAi` / `EffectMapper.TileStealthDetectionAsyncOperation`).");
        lines.Add("");
        lines.Add("| `NativeClass` | Type | `HasBridgeConstructor` | `statusBucket` | `runtimeDlc6CodeGated` | Gate Evidence |");
        lines.Add("|---|---|---|---|---|---|");
        foreach (var r in routes.Where(x => x.IsDlc6))
        {
            string ev = r.RuntimeDlc6Evidence != null ? $"`{r.RuntimeDlc6Evidence}`" : "—";
            lines.Add($"| `{r.NativeClass}` | {r.RouteType} | `{r.HasBridgeConstructor}` | `{r.StatusBucket}` | `{r.RuntimeDlc6CodeGated}` | {ev} |");
        }
        lines.Add("");

        lines.Add("## 6. Additional Runtime DLC6 Code-Gated `BridgeDirect` Routes (`runtimeDlc6CodeGated = 13` total)");
        lines.Add("");
        lines.Add("These `BridgeDirect` routes check `ConsulateFacts.Expansion()` or `ExpansionActive` directly in ");
        lines.Add("`src/HumankindLLMBridge/Orders/*.cs` (5 overlap with `dlc6-gated` above; 8 additional routes live in ");
        lines.Add("`player-wired` and are cross-tagged with `runtimeDlc6CodeGated = true`):");
        lines.Add("");
        lines.Add("| `NativeClass` | `statusBucket` | `isDlc6` | Exact Gate Site |");
        lines.Add("|---|---|---|---|");
        foreach (var r in routes.Where(x => x.RuntimeDlc6CodeGated && !x.IsDlc6))
        {
            lines.Add($"| `{r.NativeClass}` | `{r.StatusBucket}` | `{r.IsDlc6}` | `{r.RuntimeDlc6Evidence}` |");
        }
        lines.Add("");
        lines.Add("> Indirect DLC6 note: `OrderGoToAndWatchCity`, `OrderGoToAndManipulateCity`, `OrderGoToAndDisruptDistrict`, `OrderGoToAndExploitDistrict`, and `RequestManipulatedStatusEffects` depend on DLC6 infiltration/espionage state without a direct `ConsulateFacts.Expansion()` check at their constructor sites.");
        lines.Add("");

        lines.Add("## 7. Notable Excluded & Passive Highlights");
        lines.Add("");
        lines.Add("- **`engine-bug-blocked` (1)**: `OrderClearBoughtResourceAccesses` (Bug **B2**).");
        lines.Add("- **`automation-test-only` (1)**: `OrderInstantChangeFaction`.");
        lines.Add("- **Debug-overlay exclusions inside `dev-cheat-debug-excluded` (2)**: `OrderCancelEmpireWideConstruction`, `OrderStartCrisisVote`.");
        lines.Add("- **`FoWUnsafeUnwired` inside `dev-cheat-debug-excluded` (1)**: `RequestTerritoryStealthDetection`.");
        lines.Add("- **`ArenaPolicyExcluded` inside `dev-cheat-debug-excluded` (1)**: `OrderEmpireResign`.");
        lines.Add("- **`SessionOrHostOnly` inside `dev-cheat-debug-excluded` (2)**: `OrderChangeGameOption`, `OrderContinueGameAfterEndGame`.");
        lines.Add("- **`IndirectOrWrapper` inside `system-internal-or-passive` (1)**: `OrderDeclareAnyWar`.");
        string unwired = string.Join(", ", routes.Where(r => r.OriginalClassification == "UnwiredClientUtility").Select(r => $"`{r.NativeClass}`"));
        string acks = string.Join(", ", routes.Where(r => r.OriginalClassification == "PresentationAck").Select(r => $"`{r.NativeClass}`"));
        lines.Add($"- **`UnwiredClientUtility` inside `system-internal-or-passive` (5)**: {unwired}.");
        lines.Add($"- **`PresentationAck` inside `system-internal-or-passive` (11)**: {acks}.");
        lines.Add("");
        return string.Join("\n", lines);
    }

    private static (string Bucket, string Reason) ClassifyStatusBucket(
        string nativeClass,
        string originalClassification,
        bool hasBridgeConstructor,
        string toolDesc)
    {
        if (nativeClass == "OrderClearBoughtResourceAccesses")
            return ("engine-bug-blocked", Native411MatrixData.RouteBugNotes[nativeClass]);
        if (nativeClass == "OrderInstantChangeFaction")
            return ("automation-test-only", "Automation-only test order (AutomationAssertTestSetAIFaction).");
        if (Native411MatrixData.DevClassifications.Contains(originalClassification))
            return ("dev-cheat-debug-excluded", $"Excluded classification: {originalClassification}.");
        if (Native411MatrixData.DevOverlayExclusions.Contains(nativeClass))
            return ("dev-cheat-debug-excluded", "Debug/overlay-only order excluded from player actions.");
        if (hasBridgeConstructor && Native411MatrixData.PreflightDlc6LiveCandidates.Contains(nativeClass))
            return ("dlc6-gated", "Live BridgeDirect DLC6-gated route from MR27 §1.2.");
        if (originalClassification == "BridgeDirect")
        {
            if (!hasBridgeConstructor)
                throw new InvalidDataException($"BridgeDirect row missing HasBridgeConstructor=True: {nativeClass}");
            if (Native411MatrixData.RouteBugNotes.TryGetValue(nativeClass, out string? note))
                return ("player-wired", note);
            return ("player-wired", $"Live BridgeDirect route ({toolDesc}).");
        }
        if (nativeClass == "StealthDetectionAtRequest")
            return ("system-internal-or-passive", "NoUiInternalOrAi with HasBridgeConstructor=False (EffectMapper internal query; isDlc6=true).");
        return ("system-internal-or-passive", $"Non-wired {originalClassification} route ({toolDesc}).");
    }

    private static int ClassifySystem13(string nativeClass)
    {
        if (Native411MatrixData.ExplicitSystemOverrides.TryGetValue(nativeClass, out int explicitId))
            return explicitId;

        var tokens = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in PascalTokenRegex.Matches(nativeClass))
        {
            tokens.Add(m.Value.ToLowerInvariant());
        }

        if (HasSub(nativeClass, "Consulat", "International", "CivicVote", "CrisisVote", "Leverage", "Stealth", "Infiltrat", "Espionage", "Decoy") ||
            HasTok(tokens, "spy", "agent"))
            return 10;
        if (HasSub(nativeClass, "Surrender", "WarScore", "Moral") || HasTok(tokens, "peace"))
            return 8;
        if (HasTok(tokens, "battle", "siege", "sortie", "unstack", "deployment", "deploying", "retreat", "combat", "strike", "shoot", "melee", "tactical"))
            return 12;
        if (HasTok(tokens, "constructible", "construction", "constructions", "buyout") ||
            HasSub(nativeClass, "ArtificialWonder", "EmpireWideConstruction", "NationalProject", "HolySite"))
            return 3;
        if (HasTok(tokens, "technology", "technologies", "research", "science", "osmosis"))
            return 5;
        if (HasTok(tokens, "minor", "patron", "patronize", "patronage", "mercenary", "mercenaries", "liberate", "rentarmy") ||
            HasSub(nativeClass, "RentArmy"))
            return 9;
        if (HasTok(tokens, "civic", "civics", "ideology", "ideological", "religion", "religious", "tenet", "tenets", "belief", "reformation", "faith", "atheist", "secular", "revolution"))
            return 6;
        if (HasTok(tokens, "diplomatic", "diplomacy", "treaty", "agreement", "grievance", "grievances", "demand", "demands", "gift", "crisis", "relation", "relations", "alliance", "embassy", "embassies", "firstmeet", "war") ||
            HasSub(nativeClass, "FirstMeet", "DeclareAnyWar", "SphereOfInfluence"))
            return 7;
        if (HasTok(tokens, "money", "treasury", "influence", "trade", "resource", "resources", "deposit", "deposits", "extractor", "investment", "luxury", "strategic", "bankrupt"))
            return 4;
        if (HasTok(tokens, "prehistoric", "faction", "era", "affinity", "curiosity", "evolution", "tribesmen", "nomadic", "collectible", "culture", "cultural"))
            return 1;
        if (HasTok(tokens, "settlement", "settlements", "camp", "outpost", "city", "cities", "territory", "territories", "capital", "attach", "detach", "merge", "district", "districts", "terraform", "terraformation", "raze", "population", "workplace", "assignment", "banish", "sacrifice") ||
            HasSub(nativeClass, "AssignmentPolicy", "GodCityCap"))
            return 2;
        if (HasTok(tokens, "army", "armies", "unit", "units", "move", "movement", "path", "pathfind", "air", "squadron", "squadrons", "airport", "missile", "nuclear", "bombard", "bombardment", "embark", "transport", "ransack", "patrol", "forest", "heal", "disband", "upgrade", "formation", "visibility", "explore", "exploration", "veterancy"))
            return 11;
        if (HasTok(tokens, "pollution", "fame", "score", "deed", "resign", "save", "world", "camera", "notification", "narrator", "mandatories", "transaction", "transactions") ||
            HasSub(nativeClass, "EndGame", "ContinueGame", "GameOption", "VisibilityStatus"))
            return 13;

        throw new InvalidDataException($"Unclassified NativeClass (zero unclassified rows allowed): {nativeClass}");
    }

    private static (List<Dictionary<string, string>> ProofRows, Dictionary<string, Dictionary<string, string>> NativeByClass) LoadInputs(
        string proofPath,
        string nativePath)
    {
        var proofRequired = new[] { "Type", "NativeClass", "Classification", "DirectOrIndirectTool", "HasBridgeConstructor", "HasPlayerOrCursorEntry", "SeatGuard", "OwnershipGuard", "FowGuard", "NativeValidation", "ReceiptVerifier", "IlEvidenceNote" };

        var (proofHeaders, proofRows) = ReadCsv(proofPath);
        VerifyColumns(proofHeaders, proofRequired, Path.GetFileName(proofPath));
        var (nativeHeaders, nativeRows) = ReadCsv(nativePath);
        VerifyCatalogColumns(nativeHeaders, Path.GetFileName(nativePath));

        var nativeByClass = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var row in nativeRows)
        {
            string nc = row[AuditReportLabels.CatalogClass].Trim();
            if (!nativeByClass.TryAdd(nc, row))
                throw new InvalidDataException($"Duplicate native class in {Path.GetFileName(nativePath)}: {nc}");
        }

        var proofClasses = new HashSet<string>(proofRows.Select(r => r["NativeClass"].Trim()), StringComparer.Ordinal);
        if (proofClasses.Count != proofRows.Count)
            throw new InvalidDataException($"Duplicate NativeClass detected in {Path.GetFileName(proofPath)}");
        if (!proofClasses.SetEquals(nativeByClass.Keys))
            throw new InvalidDataException("NativeClass mismatch between RouteProofMatrix-411.csv and NativeRoutes-v0.6.17.csv");

        return (proofRows, nativeByClass);
    }

    internal static void VerifyCatalogColumns(HashSet<string> actual, string fileName)
    {
        var names = AuditReportLabels.CatalogColumns;
        VerifyColumns(actual, names.Keys.ToArray(), fileName, names);
    }

    private static void VerifyColumns(HashSet<string> actual, string[] required, string fileName,
        IReadOnlyDictionary<string, string>? displayNames = null)
    {
        var missing = required.Where(c => !actual.Contains(c))
            .Select(c => displayNames == null ? c : displayNames[c]).OrderBy(c => c, StringComparer.Ordinal).ToList();
        if (missing.Count > 0)
            throw new InvalidDataException($"Missing columns in {fileName}: {string.Join(", ", missing)}");
    }

    private static (HashSet<string> Headers, List<Dictionary<string, string>> Rows) ReadCsv(string path)
    {
        byte[] raw = File.ReadAllBytes(path);
        int offset = (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
        string text = Utf8NoBom.GetString(raw, offset, raw.Length - offset);
        var records = ParseRfc4180(text);
        if (records.Count == 0)
            throw new InvalidDataException($"CSV is empty: {Path.GetFileName(path)}");

        var headerList = records[0];
        var headerSet = new HashSet<string>(headerList, StringComparer.Ordinal);
        var rows = new List<Dictionary<string, string>>(records.Count - 1);
        for (int r = 1; r < records.Count; r++)
        {
            var fields = records[r];
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int c = 0; c < headerList.Count; c++)
            {
                dict[headerList[c]] = c < fields.Count ? fields[c] : string.Empty;
            }
            rows.Add(dict);
        }
        return (headerSet, rows);
    }

    private static List<List<string>> ParseRfc4180(string text)
    {
        var rows = new List<List<string>>();
        var currentRow = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false;
        int i = 0;
        while (i < text.Length)
        {
            char ch = text[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i += 2;
                        continue;
                    }
                    inQuotes = false;
                    i++;
                    continue;
                }
                if (ch == '\r')
                {
                    field.Append('\n');
                    i += (i + 1 < text.Length && text[i + 1] == '\n') ? 2 : 1;
                    continue;
                }
                field.Append(ch);
                i++;
                continue;
            }

            if (ch == '"' && field.Length == 0)
            {
                inQuotes = true;
                i++;
                continue;
            }
            if (ch == ',')
            {
                currentRow.Add(field.ToString());
                field.Clear();
                i++;
                continue;
            }
            if (ch == '\r' || ch == '\n')
            {
                currentRow.Add(field.ToString());
                field.Clear();
                rows.Add(currentRow);
                currentRow = new List<string>();
                i += (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') ? 2 : 1;
                continue;
            }
            field.Append(ch);
            i++;
        }
        if (field.Length > 0 || currentRow.Count > 0)
        {
            currentRow.Add(field.ToString());
            rows.Add(currentRow);
        }
        return rows;
    }

    private static void WriteCanonicalJson(object? value, StringBuilder sb, int depth)
    {
        if (value == null)
        {
            sb.Append("null");
            return;
        }
        if (value is bool b)
        {
            sb.Append(b ? "true" : "false");
            return;
        }
        if (value is int iv)
        {
            sb.Append(iv.ToString(CultureInfo.InvariantCulture));
            return;
        }
        if (value is string s)
        {
            AppendJsonString(sb, s);
            return;
        }
        if (value is List<object?> list)
        {
            if (list.Count == 0)
            {
                sb.Append("[]");
                return;
            }
            sb.Append("[\n");
            for (int i = 0; i < list.Count; i++)
            {
                AppendIndent(sb, depth + 1);
                WriteCanonicalJson(list[i], sb, depth + 1);
                if (i + 1 < list.Count) sb.Append(',');
                sb.Append('\n');
            }
            AppendIndent(sb, depth);
            sb.Append(']');
            return;
        }
        if (value is Dictionary<string, object?> dict)
        {
            if (dict.Count == 0)
            {
                sb.Append("{}");
                return;
            }
            sb.Append("{\n");
            var keys = dict.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            for (int i = 0; i < keys.Count; i++)
            {
                AppendIndent(sb, depth + 1);
                AppendJsonString(sb, keys[i]);
                sb.Append(": ");
                WriteCanonicalJson(dict[keys[i]], sb, depth + 1);
                if (i + 1 < keys.Count) sb.Append(',');
                sb.Append('\n');
            }
            AppendIndent(sb, depth);
            sb.Append('}');
            return;
        }
        throw new InvalidOperationException($"Unsupported JSON value type: {value.GetType().Name}");
    }

    private static void AppendIndent(StringBuilder sb, int depth)
    {
        for (int i = 0; i < depth; i++) sb.Append("  ");
    }

    private static void AppendJsonString(StringBuilder sb, string value)
    {
        sb.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20)
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }

    private static bool HasSub(string name, params string[] subs) =>
        subs.Any(s => name.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0);

    private static bool HasTok(HashSet<string> tokens, params string[] words) =>
        words.Any(w => tokens.Contains(w));

    private static bool ParseBoolStrict(string value, string fieldName, string nativeClass)
    {
        if (value == "True") return true;
        if (value == "False") return false;
        throw new InvalidDataException($"Invalid boolean '{value}' in {fieldName} for {nativeClass}");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    private static Dictionary<string, object?> Obj(params (string K, object? V)[] items)
    {
        var d = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (k, v) in items) d[k] = v;
        return d;
    }

    internal static (string JsonText, string Summary, bool HasUnexpectedDrift) BuildLayeredReport(string projectRoot)
    {
        var (routes, proofSha, nativeSha) = LoadRoutes(projectRoot);
        var known = new HashSet<string>(routes.Select(r => r.NativeClass), StringComparer.Ordinal);
        var (sitesByClass, scannedFiles) = ScanLiveBridgeConstructors(projectRoot, Path.Combine(projectRoot, "src", "HumankindLLMBridge"), known);
        var csvMissing = new List<object?>();
        var liveSyncExtra = new List<object?>();
        var liveUnexpected = new List<object?>();
        var routeObjs = new List<object?>(routes.Count);
        int csvDirect = 0, csvOrders = 0, csvReqs = 0, liveTotal = 0, liveOrders = 0, liveReqs = 0;
        int syncTotal = 0, syncLive = 0, playerEligible = 0, dlc6Wired = 0, nonDlc6Wired = 0, verifierCount = 0;
        foreach (var r in routes)
        {
            List<string> sites = sitesByClass.TryGetValue(r.NativeClass, out var found) ? found : new List<string>();
            bool hasLive = sites.Count > 0;
            bool isSync = r.OriginalClassification == "PresentationAck" || r.DirectOrIndirectTool.IndexOf("ZeroRenderBattleAckShim", StringComparison.Ordinal) >= 0;
            bool isEligible = r.OriginalClassification == "BridgeDirect" && !r.IsEditorOrder && !isSync;
            bool hasVerifier = r.ReceiptVerifier.Length > 0 && !r.ReceiptVerifier.StartsWith("N/A", StringComparison.OrdinalIgnoreCase);
            if (r.HasBridgeConstructor) { csvDirect++; if (r.RouteType == "Order") csvOrders++; else csvReqs++; }
            if (hasLive) { liveTotal++; if (r.RouteType == "Order") liveOrders++; else liveReqs++; }
            if (isSync) { syncTotal++; if (hasLive) syncLive++; }
            if (isEligible) { playerEligible++; if (r.StatusBucket == "dlc6-gated") dlc6Wired++; else if (r.StatusBucket == "player-wired") nonDlc6Wired++; }
            if (hasVerifier) verifierCount++;
            if (r.HasBridgeConstructor && !hasLive) csvMissing.Add(r.NativeClass);
            if (!r.HasBridgeConstructor && hasLive) { if (isSync) liveSyncExtra.Add(r.NativeClass); else liveUnexpected.Add(r.NativeClass); }
            string layer = hasLive
                ? (r.OriginalClassification == "BridgeDirect" ? "player-wired-direct" : (isSync ? "internal-presentation-sync" : "unexpected-live-constructor"))
                : (r.HasBridgeConstructor ? "csv-only-missing-live" : "none");
            routeObjs.Add(Obj(
                ("assemblyRef", Obj(("nativeClass", r.NativeClass), ("nativeReviewScope", r.NativeReviewScope), ("nativeValidation", r.NativeValidation), ("routeType", r.RouteType))),
                ("liveRequestOrOrder", Obj(("csvHasBridgeConstructor", r.HasBridgeConstructor), ("directOrIndirectTool", r.DirectOrIndirectTool), ("hasLiveBridgeConstructor", hasLive), ("liveConstructorLayer", layer), ("liveConstructorSites", sites.Select(s => (object?)s).ToList()))),
                ("playerPermission", Obj(("hasPlayerOrCursorEntry", r.HasPlayerOrCursorEntry), ("isEditorOrder", r.IsEditorOrder), ("isInternalPresentationSync", isSync), ("isPlayerButtonEligible", isEligible), ("originalClassification", r.OriginalClassification), ("statusBucket", r.StatusBucket))),
                ("seatAvailability", Obj(("bugIds", r.BugIds.Select(b => (object?)b).ToList()), ("fowGuard", r.FowGuard), ("isDlc6", r.IsDlc6), ("ownershipGuard", r.OwnershipGuard), ("runtimeDlc6CodeGated", r.RuntimeDlc6CodeGated), ("runtimeDlc6Evidence", r.RuntimeDlc6Evidence), ("seatGuard", r.SeatGuard))),
                ("stateEvidence", Obj(("hasReceiptVerifier", hasVerifier), ("ilEvidenceNote", r.IlEvidenceNote), ("liveSubmissionStatus", "not-evaluated-by-static-audit"), ("receiptVerifier", r.ReceiptVerifier)))));
        }
        bool hasDrift = csvMissing.Count > 0 || liveUnexpected.Count > 0;
        var root = Obj(
            ("authorityNote", "Separates assembly reference, player permission, seat availability, live Bridge constructors, and static verifier evidence. Live constructor count includes internal ZeroRenderBattleAckShim presentation-sync orders and never implies player exposure or live submission success."),
            ("diff", Obj(("csvOnlyMissingLive", csvMissing), ("liveOnlyPresentationSync", liveSyncExtra), ("unexpectedLiveOnlyClasses", liveUnexpected))),
            ("generatedBy", "tools/PlayerDataAudit/Native411MatrixBuilder.cs --layered-json"),
            ("routes", routeObjs),
            ("schemaVersion", "v1.0-R11-layered"),
            ("sources", Obj(("nativeRoutesCsv", "docs/NativeRoutes-v0.6.17.csv"), ("nativeRoutesSha256", nativeSha), ("routeProofMatrixCsv", "docs/RouteProofMatrix-411.csv"), ("routeProofMatrixSha256", proofSha), ("scannedBridgeFileCount", scannedFiles), ("scannedBridgeRoot", "src/HumankindLLMBridge"))),
            ("totals", Obj(
                ("csvBridgeDirect", csvDirect), ("csvBridgeDirectOrders", csvOrders), ("csvBridgeDirectRequests", csvReqs),
                ("dlc6GatedPlayerWiredCount", dlc6Wired), ("editorOrders", routes.Count(r => r.IsEditorOrder)),
                ("extraInLiveCount", liveSyncExtra.Count + liveUnexpected.Count), ("internalPresentationSyncConstructed", syncLive),
                ("internalPresentationSyncTotal", syncTotal), ("isDlc6Total", routes.Count(r => r.IsDlc6)),
                ("liveBridgeConstructorOrders", liveOrders), ("liveBridgeConstructorRequests", liveReqs), ("liveBridgeConstructors", liveTotal),
                ("missingInLiveCount", csvMissing.Count), ("nonDlc6PlayerWiredCount", nonDlc6Wired),
                ("orders", routes.Count(r => r.RouteType == "Order")), ("playerButtonEligibleCount", playerEligible),
                ("receiptVerifierPresentCount", verifierCount), ("requests", routes.Count(r => r.RouteType == "Request")),
                ("runtimeDlc6CodeGatedTotal", routes.Count(r => r.RuntimeDlc6CodeGated)), ("totalRoutes", routes.Count),
                ("unexpectedExtraInLiveCount", liveUnexpected.Count))));
        var sb = new StringBuilder(512 * 1024);
        WriteCanonicalJson(root, sb, 0);
        sb.Append('\n');
        string summary = $"total={routes.Count} csvBridgeDirect={csvDirect} liveConstructors={liveTotal} internalSyncLive={syncLive} playerEligible={playerEligible} missingInLive={csvMissing.Count} unexpectedLive={liveUnexpected.Count}";
        return (sb.ToString(), summary, hasDrift);
    }

    private static (Dictionary<string, List<string>> SitesByClass, int FileCount) ScanLiveBridgeConstructors(
        string projectRoot,
        string bridgeRoot,
        HashSet<string> knownClasses)
    {
        var map = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        if (!Directory.Exists(bridgeRoot))
            throw new InvalidDataException($"Bridge directory not found: {bridgeRoot}");
        int count = 0;
        foreach (string file in Directory.EnumerateFiles(bridgeRoot, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
        {
            string rel = Path.GetRelativePath(projectRoot, file).Replace('\\', '/');
            var parts = rel.Split('/');
            if (parts.Contains("bin", StringComparer.OrdinalIgnoreCase) || parts.Contains("obj", StringComparer.OrdinalIgnoreCase)) continue;
            count++;
            string cleaned = StripCSharpCommentsAndStrings(File.ReadAllText(file, Utf8NoBom));
            foreach (Match m in NewCtorRegex.Matches(cleaned))
            {
                string cls = m.Groups[1].Value;
                if (!knownClasses.Contains(cls)) continue;
                if (!map.TryGetValue(cls, out var set))
                {
                    set = new SortedSet<string>(StringComparer.Ordinal);
                    map[cls] = set;
                }
                set.Add(rel);
            }
        }
        return (map.ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.Ordinal), count);
    }

    private static string StripCSharpCommentsAndStrings(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0, n = source.Length;
        while (i < n)
        {
            char c = source[i], nx = i + 1 < n ? source[i + 1] : '\0', nx2 = i + 2 < n ? source[i + 2] : '\0';
            if (c == '/' && nx == '/')
            {
                i += 2;
                while (i < n && source[i] != '\n') i++;
            }
            else if (c == '/' && nx == '*')
            {
                i += 2;
                while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/')) { if (source[i] == '\n') sb.Append('\n'); i++; }
                i += 2;
            }
            else if ((c == '@' && nx == '"') || (((c == '$' && nx == '@') || (c == '@' && nx == '$')) && nx2 == '"'))
            {
                i += (c == '@' && nx == '"') ? 2 : 3;
                while (i < n)
                {
                    if (source[i] == '"') { if (i + 1 < n && source[i + 1] == '"') { i += 2; continue; } i++; break; }
                    if (source[i] == '\n') sb.Append('\n');
                    i++;
                }
                sb.Append(' ');
            }
            else if (c == '"' || (c == '$' && nx == '"') || c == '\'')
            {
                char quote = c == '\'' ? '\'' : '"';
                i += (c == '$' && nx == '"') ? 2 : 1;
                while (i < n)
                {
                    if (source[i] == '\\' && i + 1 < n) { i += 2; continue; }
                    if (source[i] == quote) { i++; break; }
                    i++;
                }
                sb.Append(' ');
            }
            else { sb.Append(c); i++; }
        }
        return sb.ToString();
    }

    private static string Sha256HexLower(byte[] bytes)
    {
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(bytes)).ToLowerInvariant();
    }
}
