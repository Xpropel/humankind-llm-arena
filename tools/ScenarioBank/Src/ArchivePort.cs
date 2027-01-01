using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of Verify-ArchivePair.ps1 (D01): read-only 2-pass SHA-256 inventory verification
/// plus atomic non-reusable .staging-&lt;guid&gt; archival that never deletes an existing target.
/// </summary>
public static partial class ArchivePort
{
    private static readonly string[] RequiredFiles =
    {
        "match_manifest.json", "scenario_reference.json", "action_audit.jsonl",
        "tool_calls.jsonl", "llm_calls.jsonl", "turn_metrics.jsonl", "action_view_index.jsonl"
    };

    private static readonly HashSet<string> SealedStatuses = new(StringComparer.Ordinal)
    {
        "Completed", "Failed", "PausedForPlayerInput", "PausedProviderOutage", "Paused", "Aborted"
    };

    public sealed record VerifyResult(bool Equal, string? Code, int Files, int Passes, int Writes, string InventorySha256 = "");
    public sealed record ArchiveResult(bool Ok, string? Code, string FinalPath, int Files, string InventorySha256 = "", string OperatorReportPath = "", string OperatorReportSha256 = "");

    public static VerifyResult VerifyArchive(string sourceRun, string copiedRun, bool allowMissingTurnMetricsOnZeroTurnPause = false) =>
        VerifyArchiveInternal(sourceRun, copiedRun, allowMissingTurnMetricsOnZeroTurnPause, checkCopiedFolderName: false);

    private static VerifyResult VerifyArchiveInternal(string sourceRun, string copiedRun, bool allowMissingTurnMetricsOnZeroTurnPause, bool checkCopiedFolderName)
    {
        try
        {
            string a = ResolveSealedRunPath(sourceRun);
            string b = ResolveSealedRunPath(copiedRun);
            if (Overlaps(a, b))
                throw new InvalidDataException("Overlap");

            var one = ReadSealedRunInventory(a, allowMissingTurnMetricsOnZeroTurnPause, checkFolderName: true);
            var two = ReadSealedRunInventory(b, allowMissingTurnMetricsOnZeroTurnPause, checkFolderName: checkCopiedFolderName);
            AssertInventoryEqual(one, two);
            AssertInventoryEqual(one, ReadSealedRunInventory(a, allowMissingTurnMetricsOnZeroTurnPause, checkFolderName: true));
            AssertInventoryEqual(two, ReadSealedRunInventory(b, allowMissingTurnMetricsOnZeroTurnPause, checkFolderName: checkCopiedFolderName));
            return new VerifyResult(true, null, one.Count, 2, 0, ComputeInventorySha256(one));
        }
        catch (InvalidDataException ex)
        {
            string code = IsKnownCode(ex.Message) ? ex.Message : "ReadError";
            return new VerifyResult(false, code, 0, 0, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return new VerifyResult(false, "ReadError", 0, 0, 0);
        }
    }

    public static ArchiveResult ArchiveRun(string sourceRun, string destinationParent, string? runName = null, bool allowPausedZeroTurn = false, string? operatorReportPath = null)
    {
        string finalDir = string.Empty;
        try
        {
            string a = ResolveSealedRunPath(sourceRun);
            // Validate existing ancestors without creating even an empty directory.
            string parent = ResolveDirectoryNoSymlink(destinationParent, createIfMissing: false, allowMissing: true);
            string name = string.IsNullOrWhiteSpace(runName) ? Path.GetFileName(a) : runName.Trim();
            ScenarioJson.Require(!string.IsNullOrEmpty(name) && name.IndexOfAny(new[] { '/', '\\', ':' }) < 0 && name != "." && name != "..", "InvalidRunName");
            finalDir = Path.Combine(parent, name);
            if (EntryAttributes(finalDir).HasValue)
                return new ArchiveResult(false, "DestinationExists", finalDir, 0);
            if (Overlaps(a, parent)) return new ArchiveResult(false, "Overlap", finalDir, 0);

            var srcCheck = ReadSealedRunInventory(a, allowPausedZeroTurn, checkFolderName: true);
            PreparedOperatorReport? opReport = PreserveOperatorReportIfPresent(a, parent, operatorReportPath);
            CheckOperatorDestination(parent, name, opReport);
            ResolveDirectoryNoSymlink(parent, createIfMissing: true);
            if (EntryAttributes(finalDir).HasValue)
                return new ArchiveResult(false, "DestinationExists", finalDir, 0);
            string stagingDir = Path.Combine(parent, name + ".staging-" + Guid.NewGuid().ToString("N"));
            if (EntryAttributes(stagingDir).HasValue)
                return new ArchiveResult(false, "StagingCollision", finalDir, 0);
            Directory.CreateDirectory(stagingDir);
            ResolveSealedRunPath(stagingDir);
            bool moved = false;
            try
            {
                CopyTreeWithRetry(a, stagingDir);

                VerifyResult stagedVerify = VerifyArchiveInternal(a, stagingDir, allowPausedZeroTurn, checkCopiedFolderName: false);
                if (!stagedVerify.Equal)
                    return new ArchiveResult(false, stagedVerify.Code ?? "StagingVerifyFailed", finalDir, 0);

                // Atomic move into non-existent target; never delete an existing destination.
                CheckOperatorDestination(parent, name, opReport);
                if (EntryAttributes(finalDir).HasValue)
                    return new ArchiveResult(false, "DestinationExists", finalDir, 0);
                Directory.Move(stagingDir, finalDir);
                moved = true;
            }
            finally
            {
                if (!moved && Directory.Exists(stagingDir))
                {
                    try { Directory.Delete(stagingDir, recursive: true); }
                    catch (IOException ex) { Console.Error.WriteLine($"[ArchivePort] staging cleanup failed for '{stagingDir}': {ex.Message}"); }
                }
            }

            VerifyResult finalVerify = VerifyArchiveInternal(a, finalDir, allowPausedZeroTurn, checkCopiedFolderName: false);
            if (!finalVerify.Equal)
                return new ArchiveResult(false, finalVerify.Code ?? "PostMoveVerifyFailed", finalDir, 0);
            var (opDst, opSha) = CommitPreparedOperatorReport(parent, opReport);
            return new ArchiveResult(true, null, finalDir, srcCheck.Count, finalVerify.InventorySha256, opDst, opSha);
        }
        catch (InvalidDataException ex)
        {
            string code = IsKnownCode(ex.Message) ? ex.Message : "ReadError";
            return new ArchiveResult(false, code, finalDir, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return new ArchiveResult(false, "ReadError", finalDir, 0);
        }
    }

    public static int RunCli(string[] args)
    {
        if (args.Length >= 1 && args[0] == "verify-archive")
        {
            string? src = null, dst = null;
            bool allowPausedZero = false;
            for (int i = 1; i < args.Length; i++)
            {
                if (args[i] == "--allow-paused-zero-turn") allowPausedZero = true;
                else if (src == null) src = args[i];
                else if (dst == null) dst = args[i];
                else { Console.Error.WriteLine("Usage: verify-archive <sourceRun> <copiedRun> [--allow-paused-zero-turn]"); return 2; }
            }
            if (src == null || dst == null) { Console.Error.WriteLine("Usage: verify-archive <sourceRun> <copiedRun> [--allow-paused-zero-turn]"); return 2; }
            VerifyResult res = VerifyArchive(src, dst, allowPausedZero);
            Console.WriteLine(new JsonObject
            {
                ["Equal"] = res.Equal, ["Code"] = res.Code, ["Files"] = res.Files,
                ["Passes"] = res.Passes, ["Writes"] = res.Writes, ["InventorySha256"] = res.InventorySha256
            }.ToJsonString(ScenarioJson.CompactJson));
            return res.Equal ? 0 : 1;
        }
        if (args.Length >= 1 && args[0] == "archive-run")
        {
            string? src = null, dstParent = null, name = null, opReport = null;
            bool allowPausedZero = false;
            for (int i = 1; i < args.Length; i++)
            {
                if (args[i] == "--allow-paused-zero-turn") allowPausedZero = true;
                else if (args[i] == "--name" && i + 1 < args.Length) name = args[++i];
                else if (args[i] == "--operator-report" && i + 1 < args.Length) opReport = args[++i];
                else if (src == null) src = args[i];
                else if (dstParent == null) dstParent = args[i];
                else { Console.Error.WriteLine("Usage: archive-run <sourceRun> <destParent> [--name <runName>] [--allow-paused-zero-turn] [--operator-report <path>]"); return 2; }
            }
            if (src == null || dstParent == null) { Console.Error.WriteLine("Usage: archive-run <sourceRun> <destParent> [--name <runName>] [--allow-paused-zero-turn] [--operator-report <path>]"); return 2; }
            ArchiveResult res = ArchiveRun(src, dstParent, name, allowPausedZero, opReport);
            Console.WriteLine(new JsonObject
            {
                ["Ok"] = res.Ok, ["Code"] = res.Code, ["FinalPath"] = res.FinalPath, ["Files"] = res.Files,
                ["InventorySha256"] = res.InventorySha256,
                ["OperatorReportPath"] = res.OperatorReportPath,
                ["OperatorReportSha256"] = res.OperatorReportSha256
            }.ToJsonString(ScenarioJson.CompactJson));
            return res.Ok ? 0 : 1;
        }
        Console.Error.WriteLine("Usage: archive-run <src> <dstParent> | verify-archive <src> <dst>");
        return 2;
    }

    private static bool Overlaps(string first, string second)
    {
        static string Prefix(string path) => Path.EndsInDirectorySeparator(path) ? path : path + Path.DirectorySeparatorChar;
        string a = Prefix(first), b = Prefix(second);
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
    }

    private static FileAttributes? EntryAttributes(string path)
    {
        try { return File.GetAttributes(path); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private static string ResolveSealedRunPath(string value) => ResolveDirectoryNoSymlink(value, createIfMissing: false);

    private static string ResolveDirectoryNoSymlink(string value, bool createIfMissing, bool allowMissing = false)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException("NotDirectory");
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
        var ancestors = new Stack<DirectoryInfo>();
        for (DirectoryInfo? part = new(full); part != null; part = part.Parent) ancestors.Push(part);
        foreach (var part in ancestors)
        {
            var attributes = EntryAttributes(part.FullName);
            if (!attributes.HasValue)
            {
                if (part.Parent == null) throw new InvalidDataException("NotDirectory");
                if (allowMissing) break;
                if (!createIfMissing) throw new InvalidDataException("NotDirectory");
                Directory.CreateDirectory(part.FullName);
                attributes = File.GetAttributes(part.FullName);
            }
            if (attributes.Value.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("ReparsePoint");
            if (!attributes.Value.HasFlag(FileAttributes.Directory)) throw new InvalidDataException("NotDirectory");
            if (part.LinkTarget != null) throw new InvalidDataException("ReparsePoint");
        }
        return full;
    }

    private static void CheckOperatorDestination(string parent, string name, PreparedOperatorReport? report)
    {
        // A later run may publish a report even if this run has none.
        if (name.TrimEnd(' ', '.').Equals("operator_reports", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Overlap");
        if (report == null) return;
        string folder = ResolveDirectoryNoSymlink(Path.Combine(parent, "operator_reports"), createIfMissing: false, allowMissing: true);
        if (EntryAttributes(Path.Combine(folder, "match_manifest.json")).HasValue)
            throw new InvalidDataException("Overlap");
        foreach (var (path, expected) in new[] { (report.DestFilePath, report.DestFileExists), (report.DestShaPath, report.DestShaExists) })
        {
            var attributes = EntryAttributes(path);
            if (attributes.HasValue && attributes.Value.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("ReparsePoint");
            if (attributes.HasValue != expected || attributes.HasValue && attributes.Value.HasFlag(FileAttributes.Directory))
                throw new InvalidDataException("ContentMismatch");
        }
    }

    private static Dictionary<string, string> ReadSealedRunInventory(string root, bool allowPausedZeroTurn, bool checkFolderName = true)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (stack.Count > 0)
        {
            string here = stack.Pop();
            foreach (string entry in Directory.EnumerateFileSystemEntries(here))
            {
                if (here == root && Path.GetFileName(entry).Equals("action_view_index.pending", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("UnsealedRun");
                var attrs = File.GetAttributes(entry);
                if (attrs.HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidDataException("ReparsePoint");
                if (Directory.Exists(entry))
                {
                    if (new DirectoryInfo(entry).LinkTarget != null) throw new InvalidDataException("ReparsePoint");
                    stack.Push(entry);
                    continue;
                }
                var fi = new FileInfo(entry);
                if (fi.LinkTarget != null) throw new InvalidDataException("ReparsePoint");
                string rel = entry.Substring(root.Length + 1).Replace('\\', '/');
                if (files.ContainsKey(rel)) throw new InvalidDataException("AmbiguousName");
                using var fs = new FileStream(entry, FileMode.Open, FileAccess.Read, FileShare.Read);
                string hash = Convert.ToHexString(SHA256.HashData(fs));
                files[rel] = string.Concat(rel, "|", fi.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), "|", hash);
            }
        }
        if (!files.ContainsKey("match_manifest.json")) throw new InvalidDataException("MissingRequiredFile");
        JsonObject meta = ScenarioJson.ReadStrictObject(Path.Combine(root, "match_manifest.json"));
        string status = ScenarioJson.GetStrOrNull(meta, "Status") ?? string.Empty;
        string runId = ScenarioJson.GetStrOrNull(meta, "RunId") ?? string.Empty;
        if (!SealedStatuses.Contains(status) || string.IsNullOrWhiteSpace(runId))
            throw new InvalidDataException("UnsealedRun");

        bool zeroTurnPause = allowPausedZeroTurn &&
                             status is "PausedForPlayerInput" or "PausedProviderOutage" &&
                             ScenarioJson.IsExactInt(meta["TotalTurnsCompleted"], out long done) && done == 0;
        foreach (string req in RequiredFiles)
        {
            if (zeroTurnPause && req == "turn_metrics.jsonl") continue;
            if (!files.ContainsKey(req)) throw new InvalidDataException("MissingRequiredFile");
        }
        bool hasOpening = files.Keys.Any(k => k.StartsWith("turns/turn_", StringComparison.OrdinalIgnoreCase) &&
                                              k.EndsWith("/human_view.json.gz", StringComparison.OrdinalIgnoreCase));
        if (!hasOpening) throw new InvalidDataException("MissingOpening");
        ValidateSealedRunContent(root, files, meta, zeroTurnPause, checkFolderName);
        return files;
    }

    private static string ComputeInventorySha256(Dictionary<string, string> inv)
    {
        var sb = new System.Text.StringBuilder();
        foreach (string key in inv.Keys.OrderBy(k => k, StringComparer.Ordinal))
            sb.Append(inv[key]).Append('\n');
        return Convert.ToHexString(SHA256.HashData(ScenarioJson.Utf8NoBom.GetBytes(sb.ToString())));
    }

    private static void AssertInventoryEqual(Dictionary<string, string> a, Dictionary<string, string> b)
    {
        if (a.Count != b.Count) throw new InvalidDataException("CountMismatch");
        foreach (var kv in a)
        {
            if (!b.TryGetValue(kv.Key, out string? bv)) throw new InvalidDataException("PathMismatch");
            if (!string.Equals(kv.Value, bv, StringComparison.Ordinal)) throw new InvalidDataException("ContentMismatch");
        }
    }

    private static void CopyTreeWithRetry(string srcRoot, string dstRoot)
    {
        Directory.CreateDirectory(dstRoot);
        foreach (string dir in Directory.EnumerateDirectories(srcRoot, "*", SearchOption.AllDirectories))
        {
            string rel = dir.Substring(srcRoot.Length + 1);
            Directory.CreateDirectory(Path.Combine(dstRoot, rel));
        }
        foreach (string file in Directory.EnumerateFiles(srcRoot, "*", SearchOption.AllDirectories))
        {
            string rel = file.Substring(srcRoot.Length + 1);
            string dst = Path.Combine(dstRoot, rel);
            for (int attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    using var srcFs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                    using var dstFs = new FileStream(dst, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    srcFs.CopyTo(dstFs);
                    break;
                }
                catch (IOException) when (attempt < 7)
                {
                    Thread.Sleep(50 * (attempt + 1));
                }
            }
        }
    }

    // G01/G04/F05: resolve and strictly validate <Id>.operator.json BEFORE staging or publish.
    // Preserves validated report + .sha256 in <destParent>/operator_reports/ so verify-archive stays 1:1.
    private static PreparedOperatorReport? PreserveOperatorReportIfPresent(string sourceRun, string destParent, string? explicitPath)
    {
        string refPath = Path.Combine(sourceRun, "scenario_reference.json");
        string manPath = Path.Combine(sourceRun, "match_manifest.json");
        JsonObject refDoc = File.Exists(refPath) ? ReadStrictJsonObjectStrict(refPath) : new JsonObject();
        JsonObject manDoc = File.Exists(manPath) ? ReadStrictJsonObjectStrict(manPath) : new JsonObject();
        string? prepId = ScenarioJson.GetStrOrNull(refDoc, "PreparationId");
        if (string.IsNullOrWhiteSpace(prepId))
            prepId = ScenarioJson.GetStrOrNull(refDoc, "Id");
        string? manPrep = ScenarioJson.GetStrOrNull(manDoc, "PreparationId");
        if (string.IsNullOrWhiteSpace(manPrep))
            manPrep = ScenarioJson.GetStrOrNull(manDoc, "Id");
        string resolvedId = ResolvePreparationIdentity(refDoc, manDoc);
        if (string.IsNullOrWhiteSpace(resolvedId))
            resolvedId = !string.IsNullOrWhiteSpace(prepId) ? prepId : (manPrep ?? string.Empty);
        return PrepareOperatorReport(sourceRun, destParent, explicitPath, resolvedId, refDoc, manDoc);
    }

    private static bool IsKnownCode(string msg) => msg is
        "NotDirectory" or "ReparsePoint" or "AmbiguousName" or "UnreadableFile" or
        "MissingRequiredFile" or "UnsealedRun" or "MissingOpening" or "CountMismatch" or
        "PathMismatch" or "ContentMismatch" or "Overlap" or
        "IdentityMismatch" or "InvalidJsonContent" or "EmptyRequiredLedger" or
        "IndexReferenceInvalid" or "InvalidOpeningPath" or "InvalidGzip" or
        "OpeningIdentityMismatch" or "MissingSeatOpening" or
        "MissingOperatorReport" or "AmbiguousOperatorReport";

    public static int RunSelfTest(string repoRoot)
    {
        _ = repoRoot;
        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_archive_");
        try
        {
            string src = Path.Combine(tmp, "src_run");
            string dstParent = Path.Combine(tmp, "archive");
            Directory.CreateDirectory(Path.Combine(src, "turns", "turn_0001", "empire_0"));
            Directory.CreateDirectory(dstParent);
            Directory.CreateDirectory(Path.Combine(src, "action_views"));
            byte[] avRaw = ScenarioJson.Utf8NoBom.GetBytes("{\"Meta\":{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":1,\"EmpireIndex\":0,\"SandboxFrame\":10}}\n");
            string avSha = Convert.ToHexString(SHA256.HashData(avRaw)).ToLowerInvariant();
            File.WriteAllBytes(Path.Combine(src, "action_views", "T0001_E0_seq0001_pre_action.json"), avRaw);
            foreach (string req in RequiredFiles)
            {
                string body = req switch
                {
                    "match_manifest.json" => "{\"RunId\":\"src_run\",\"Status\":\"Completed\",\"TotalTurnsCompleted\":1,\"TotalCommandsExecuted\":1,\"TotalLlmCalls\":1,\"TotalToolCalls\":1,\"FirstRecordedTurn\":1,\"LastRecordedTurn\":1,\"GameId\":\"g1\",\"LastLoadId\":\"l1\"}\n",
                    "scenario_reference.json" => "{\"Players\":[0],\"Turn\":1,\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Verified\":true}\n",
                    "action_view_index.jsonl" => $"{{\"Seq\":1,\"Turn\":1,\"Seat\":0,\"SandboxFrame\":10,\"Stage\":\"pre_action\",\"Bytes\":{avRaw.Length},\"Sha256\":\"{avSha}\",\"RelativePath\":\"action_views/T0001_E0_seq0001_pre_action.json\",\"Deduplicated\":false}}\n",
                    _ => "{\"Turn\":1,\"EmpireIndex\":0}\n"
                };
                File.WriteAllText(Path.Combine(src, req), body, ScenarioJson.Utf8NoBom);
            }
            byte[] viewRaw = ScenarioJson.Utf8NoBom.GetBytes("{\"Meta\":{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":1,\"EmpireIndex\":0,\"SandboxFrame\":10}}\n");
            using (var gzOut = new FileStream(Path.Combine(src, "turns", "turn_0001", "empire_0", "human_view.json.gz"), FileMode.Create, FileAccess.Write))
            using (var gz = new System.IO.Compression.GZipStream(gzOut, System.IO.Compression.CompressionLevel.Fastest))
                gz.Write(viewRaw, 0, viewRaw.Length);

            ArchiveResult arch = ArchiveRun(src, dstParent, "run_ok");
            ScenarioJson.Check(arch.Ok && arch.Files == 9, "archive-run succeeds");
            VerifyResult ver = VerifyArchive(src, arch.FinalPath);
            ScenarioJson.Check(ver.Equal && ver.Passes == 2 && ver.Writes == 0 &&
                               ScenarioJson.IsHex64(ver.InventorySha256, upperOnly: true) &&
                               arch.InventorySha256 == ver.InventorySha256, "verify-archive 2-pass match and canonical InventorySha256");

            string pending = Path.Combine(src, "action_view_index.pending");
            File.WriteAllBytes(pending, [1]);
            ScenarioJson.Check(VerifyArchive(src, arch.FinalPath).Code == "UnsealedRun" &&
                File.ReadAllBytes(pending) is [1], "an uncertain action page cannot be sealed");
            File.Delete(pending);
            Directory.CreateDirectory(pending);
            ScenarioJson.Check(VerifyArchive(src, arch.FinalPath).Code == "UnsealedRun" &&
                Directory.Exists(pending), "a pending marker directory blocks publication");
            Directory.Delete(pending);

            // Refuse existing target without deleting it.
            ArchiveResult dup = ArchiveRun(src, dstParent, "run_ok");
            ScenarioJson.Check(!dup.Ok && dup.Code == "DestinationExists" && Directory.Exists(arch.FinalPath), "existing target preserved");

            // Corrupt 1 byte in copy -> ContentMismatch.
            string bad = Path.Combine(tmp, "bad_copy");
            CopyTreeWithRetry(src, bad);
            File.WriteAllText(Path.Combine(bad, "tool_calls.jsonl"), "{\"x\":1}\n", ScenarioJson.Utf8NoBom);
            ScenarioJson.Check(!VerifyArchive(src, bad).Equal && VerifyArchive(src, bad).Code == "ContentMismatch", "content mismatch caught");

            // Overlap rejected.
            ScenarioJson.Check(VerifyArchive(src, src).Code == "Overlap", "overlap rejected");

            // Unsealed status rejected.
            string unsealed = Path.Combine(tmp, "unsealed");
            CopyTreeWithRetry(src, unsealed);
            File.WriteAllText(Path.Combine(unsealed, "match_manifest.json"), "{\"RunId\":\"unsealed\",\"Status\":\"Running\"}\n", ScenarioJson.Utf8NoBom);
            ScenarioJson.Check(VerifyArchive(unsealed, bad).Code == "UnsealedRun", "unsealed rejected");

            // Paused 0-turn without turn_metrics.jsonl allowed only with explicit opt-in flag.
            string pz = Path.Combine(tmp, "paused0");
            CopyTreeWithRetry(src, pz);
            File.Delete(Path.Combine(pz, "turn_metrics.jsonl"));
            File.WriteAllText(Path.Combine(pz, "match_manifest.json"), "{\"RunId\":\"paused0\",\"Status\":\"PausedForPlayerInput\",\"TotalTurnsCompleted\":0}\n", ScenarioJson.Utf8NoBom);
            ScenarioJson.Check(VerifyArchive(pz, pz + "_x").Code == "NotDirectory", "missing dir");
            ArchiveResult pzArch = ArchiveRun(pz, dstParent, "run_pz", allowPausedZeroTurn: true);
            ScenarioJson.Check(pzArch.Ok && VerifyArchive(pz, pzArch.FinalPath, allowMissingTurnMetricsOnZeroTurnPause: true).Equal, "paused 0-turn opt-in");
            ScenarioJson.Check(VerifyArchive(pz, pzArch.FinalPath, allowMissingTurnMetricsOnZeroTurnPause: false).Code == "MissingRequiredFile", "default requires turn_metrics");

            // F05: auto-discover <Id>.operator.json when scenario_reference.json omits PreparationId.
            string opCaseDir = Path.Combine(tmp, "id_case");
            string opSrc = Path.Combine(opCaseDir, "id_src");
            string opSrcReports = Path.Combine(opCaseDir, "operator_reports");
            string opDstParent = Path.Combine(tmp, "id_archive");
            CopyTreeWithRetry(src, opSrc);
            Directory.CreateDirectory(opSrcReports);
            string hexId = "0123456789abcdef0123456789abcdef";
            File.WriteAllText(Path.Combine(opSrc, "match_manifest.json"), "{\"RunId\":\"id_src\",\"Status\":\"Completed\",\"TotalTurnsCompleted\":1,\"TotalCommandsExecuted\":1,\"TotalLlmCalls\":1,\"TotalToolCalls\":1,\"FirstRecordedTurn\":1,\"LastRecordedTurn\":1,\"GameId\":\"g1\",\"LastLoadId\":\"l1\"}\n", ScenarioJson.Utf8NoBom);
            File.WriteAllText(Path.Combine(opSrc, "scenario_reference.json"), $"{{\"Id\":\"{hexId}\",\"Players\":[0],\"Turn\":1,\"StopTurn\":2,\"GameId\":\"g1\",\"LoadId\":\"l1\",\"RequireManualBattles\":true,\"FingerprintVersion\":14,\"SandboxFrame\":10,\"Verified\":true}}\n", ScenarioJson.Utf8NoBom);
            byte[] opRaw = ScenarioJson.Utf8NoBom.GetBytes($"{{\"Schema\":2,\"PreparationId\":\"{hexId}\",\"ConditionsMet\":true,\"Failures\":[],\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":1,\"FingerprintVersion\":14,\"StartFrame\":10,\"EndFrame\":10,\"Plan\":{{\"TargetTurn\":1,\"Players\":{{\"Seats\":[0],\"Turns\":1,\"ManualBattles\":true}}}},\"Seats\":[{{\"Seat\":0,\"Turn\":1,\"IsAlive\":true}}]}}\n");
            string opSha = Convert.ToHexString(SHA256.HashData(opRaw));
            File.WriteAllBytes(Path.Combine(opSrcReports, "plan." + hexId + ".operator.json"), opRaw);
            ArchiveResult opArch = ArchiveRun(opSrc, opDstParent, "id_ok");
            ScenarioJson.Check(opArch.Ok && opArch.Files == 9 &&
                               !string.IsNullOrEmpty(opArch.OperatorReportPath) &&
                               File.Exists(opArch.OperatorReportPath) &&
                               opArch.OperatorReportSha256 == opSha &&
                               File.Exists(opArch.OperatorReportPath + ".sha256") &&
                               File.ReadAllText(opArch.OperatorReportPath + ".sha256", ScenarioJson.Utf8NoBom).StartsWith(opSha + "  ", StringComparison.Ordinal) &&
                               VerifyArchive(opSrc, opArch.FinalPath).Equal,
                               "F05 operator report auto-discovered via scenario_reference.json Id");

            CheckIndexedViews(tmp, src);
            CheckPackedViews(tmp, src);
            CheckArchiveDestinations(tmp, src, opSrc, unsealed);
            Console.WriteLine("ArchivePort self-test: 9/9 passed");
            return 0;
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
    }
}
