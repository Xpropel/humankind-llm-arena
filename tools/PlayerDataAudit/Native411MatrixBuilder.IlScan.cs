using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static partial class Native411MatrixBuilder
{
    // SR-20 (D16): Exact 5 ZeroRenderBattleAckShim-only internal presentation-sync order constructors.
    // Order 137 (OrderBattleResultAcknowledge) stays in BridgeDirect / playerRequestableCount=221
    // because PlayerBattleOrders.cs:159 exposes it directly to players (with shim lock to state 17).
    // Orders 152 (OrderBattleUnitActionAcknowledge) and 154 (OrderBattleUnitActionServerAcknowledge)
    // are intentionally absent — never emitted by ZeroRenderBattleAckShim.
    internal static readonly IReadOnlyDictionary<int, string> InternalSyncOnlyOrderIds =
        new Dictionary<int, string>
        {
            [132] = "OrderBattleEndUnstack",
            [134] = "OrderBattleUnstackAcknowledge",
            [135] = "OrderBattleDeploymentAcknowledge",
            [138] = "OrderBattleRoundAcknowledge",
            [153] = "OrderBattleUnitActionClientAcknowledge"
        };

    private static int RunFourColumnScanCli(
        string projectRoot,
        string? bridgeDllPath,
        string? gameDllPath,
        string? outJsonPath,
        string? archiveDir,
        bool checkOnly)
    {
        var (jsonText, summary, hasDrift) = BuildFourColumnReport(projectRoot, bridgeDllPath, gameDllPath, archiveDir);
        byte[] bytes = Utf8NoBom.GetBytes(jsonText);
        string sha = Sha256HexLower(bytes);
        if (outJsonPath == null)
        {
            Console.WriteLine($"SCAN sha256={sha} drift={hasDrift} {summary}");
            return hasDrift ? 1 : 0;
        }
        if (checkOnly)
        {
            bool match = File.Exists(outJsonPath) && File.ReadAllBytes(outJsonPath).AsSpan().SequenceEqual(bytes);
            Console.WriteLine($"CHECK scanMatch={match} scanSha256={sha} drift={hasDrift} {summary}");
            return (match && !hasDrift) ? 0 : 1;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(outJsonPath) ?? projectRoot);
        File.WriteAllBytes(outJsonPath, bytes);
        Console.WriteLine($"Wrote {outJsonPath} (sha256={sha})");
        Console.WriteLine(summary);
        return hasDrift ? 1 : 0;
    }

    internal static (string JsonText, string Summary, bool HasUnexpectedDrift) BuildFourColumnReport(
        string projectRoot,
        string? bridgeDllPath,
        string? gameDllPath,
        string? archiveDir)
    {
        var (routes, proofSha, nativeSha) = LoadRoutes(projectRoot);
        var known = new HashSet<string>(routes.Select(r => r.NativeClass), StringComparer.Ordinal);
        bool dllScanPerformed = !string.IsNullOrEmpty(bridgeDllPath) && !string.IsNullOrEmpty(gameDllPath);
        Dictionary<string, List<string>> sitesByClass;
        int scannedUnits;
        string ilScanMode;
        if (dllScanPerformed)
        {
            (sitesByClass, scannedUnits) = ScanBridgeDllConstructors(bridgeDllPath!, gameDllPath!, known);
            ilScanMode = "cecil-il-dll-scan";
        }
        else
        {
            (sitesByClass, scannedUnits) = ScanLiveBridgeConstructors(
                projectRoot, Path.Combine(projectRoot, "src", "HumankindLLMBridge"), known);
            ilScanMode = "offline-static-source";
        }

        var internalSyncClasses = new HashSet<string>(InternalSyncOnlyOrderIds.Values, StringComparer.Ordinal);
        var missingCsvDirect = new List<object?>();
        var observedSyncOnly = new List<object?>();
        var unexpectedObserved = new List<object?>();
        var rowEntries = new List<object?>(routes.Count);
        int playerRequestableCount = 0;
        int internalSyncConstructedCount = 0;
        int observedTotalCount = 0;

        foreach (var r in routes)
        {
            List<string> sites = sitesByClass.TryGetValue(r.NativeClass, out var found) ? found : new List<string>();
            bool hasCtor = sites.Count > 0;
            bool isInternalSyncOnly = internalSyncClasses.Contains(r.NativeClass);
            if (r.HasBridgeConstructor) playerRequestableCount++;
            if (hasCtor)
            {
                observedTotalCount++;
                if (isInternalSyncOnly)
                {
                    internalSyncConstructedCount++;
                    observedSyncOnly.Add(r.NativeClass);
                }
                else if (!r.HasBridgeConstructor)
                {
                    unexpectedObserved.Add(r.NativeClass);
                }
            }
            else if (r.HasBridgeConstructor)
            {
                missingCsvDirect.Add(r.NativeClass);
            }
            rowEntries.Add(Obj(
                ("hasBridgeConstructor", r.HasBridgeConstructor),
                ("hasInternalSyncConstructor", isInternalSyncOnly && hasCtor),
                ("hasObservedConstructor", hasCtor),
                ("nativeClass", r.NativeClass),
                ("routeType", r.RouteType),
                ("sites", sites.Select(s => (object?)s).ToList())));
        }

        int? liveHitLegalCount = archiveDir != null ? CountLiveHitLegalOrders(archiveDir, known) : null;
        bool hasDrift = missingCsvDirect.Count > 0 || unexpectedObserved.Count > 0 ||
            internalSyncConstructedCount != InternalSyncOnlyOrderIds.Count;
        var root = Obj(
            ("authorityNote", "Reconciles BridgeDirect playerRequestableCount=221 against ZeroRenderBattleAckShim internal sync-only constructors (132,134,135,138,153; excludes 152 and 154). Internal sync orders are NOT player capability. OrderBattleResultAcknowledge (137) remains in playerRequestableCount with its state-17 shim lock."),
            ("diff", Obj(
                ("missingCsvBridgeDirect", missingCsvDirect),
                ("observedInternalSyncOnly", observedSyncOnly),
                ("unexpectedObservedClasses", unexpectedObserved))),
            ("generatedBy", "tools/PlayerDataAudit/Native411MatrixBuilder.IlScan.cs"),
            ("ilScanMode", ilScanMode),
            ("internalSyncOnlyOrderIds", InternalSyncOnlyOrderIds.OrderBy(kv => kv.Key)
                .Select(kv => (object?)Obj(("nativeClass", kv.Value), ("orderId", kv.Key))).ToList()),
            ("offlineStaticMode", !dllScanPerformed),
            ("routes", rowEntries),
            ("schemaVersion", "v1.0-SR20-D16-four-column"),
            ("sources", Obj(
                ("archiveDirScanned", archiveDir != null),
                ("bridgeDllPath", dllScanPerformed ? Path.GetFileName(bridgeDllPath) : null),
                ("gameDllPath", dllScanPerformed ? Path.GetFileName(gameDllPath) : null),
                ("nativeRoutesSha256", nativeSha),
                ("routeProofMatrixSha256", proofSha),
                ("scannedUnitCount", scannedUnits))),
            ("totals", Obj(
                ("bridgeDirectCount", playerRequestableCount),
                ("internalSyncConstructedCount", internalSyncConstructedCount),
                ("liveHitLegalCount", liveHitLegalCount),
                ("observedBridgeConstructorsCount", dllScanPerformed ? (object?)observedTotalCount : null),
                ("playerRequestableCount", playerRequestableCount),
                ("sourceScannedConstructorsCount", dllScanPerformed ? null : (object?)observedTotalCount),
                ("totalRoutes", routes.Count))));
        var sb = new StringBuilder(256 * 1024);
        WriteCanonicalJson(root, sb, 0);
        sb.Append('\n');
        string liveLabel = liveHitLegalCount.HasValue ? liveHitLegalCount.Value.ToString() : "null";
        string observedLabel = dllScanPerformed ? observedTotalCount.ToString() : $"null(source={observedTotalCount})";
        string summary = $"mode={ilScanMode} playerRequestable={playerRequestableCount} internalSync={internalSyncConstructedCount} observedIl={observedLabel} liveHitLegal={liveLabel} missing={missingCsvDirect.Count} unexpected={unexpectedObserved.Count}";
        return (sb.ToString(), summary, hasDrift);
    }

    private static (Dictionary<string, List<string>> SitesByClass, int MethodCount) ScanBridgeDllConstructors(
        string bridgeDllPath,
        string gameDllPath,
        HashSet<string> knownClasses)
    {
        if (!File.Exists(bridgeDllPath))
            throw new FileNotFoundException($"Bridge DLL not found: {bridgeDllPath}");
        if (!File.Exists(gameDllPath))
            throw new FileNotFoundException($"Game assembly not found: {gameDllPath}");

        using var gameModule = ModuleDefinition.ReadModule(gameDllPath);
        var gameTypes = new HashSet<string>(gameModule.GetTypes().Select(t => t.Name), StringComparer.Ordinal);
        var validTargets = new HashSet<string>(knownClasses.Where(gameTypes.Contains), StringComparer.Ordinal);
        if (validTargets.Count != knownClasses.Count)
            throw new InvalidDataException($"Game assembly matched {validTargets.Count}/{knownClasses.Count} known Order*/Request* classes.");

        var map = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        int methods = 0;
        using var bridgeModule = ModuleDefinition.ReadModule(bridgeDllPath);
        foreach (var type in bridgeModule.GetTypes())
        {
            foreach (var method in type.Methods)
            {
                if (!method.HasBody) continue;
                methods++;
                foreach (var instr in method.Body.Instructions)
                {
                    if (instr.OpCode != OpCodes.Newobj || instr.Operand is not MethodReference ctor) continue;
                    string cls = ctor.DeclaringType.Name;
                    if (!validTargets.Contains(cls)) continue;
                    if (!map.TryGetValue(cls, out var set))
                    {
                        set = new SortedSet<string>(StringComparer.Ordinal);
                        map[cls] = set;
                    }
                    set.Add($"{type.FullName}.{method.Name}");
                }
            }
        }
        return (map.ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.Ordinal), methods);
    }

    private static int CountLiveHitLegalOrders(string archiveDir, HashSet<string> knownClasses)
    {
        string auditPath = Path.Combine(archiveDir, "action_audit.jsonl");
        if (!File.Exists(auditPath))
            throw new FileNotFoundException($"Archive action_audit.jsonl not found: {auditPath}");
        var hit = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in File.ReadLines(auditPath, Utf8NoBom))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            var el = doc.RootElement;
            if (!el.TryGetProperty("Succeeded", out var sEl) || sEl.ValueKind != JsonValueKind.True) continue;
            if (!el.TryGetProperty("OrderResponse", out var rEl) || rEl.GetString() != "Valid") continue;
            if (!el.TryGetProperty("OrderType", out var tEl)) continue;
            string? orderType = tEl.GetString();
            if (!string.IsNullOrEmpty(orderType) && knownClasses.Contains(orderType))
                hit.Add(orderType);
        }
        return hit.Count;
    }
}
