using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

public static class WarHistoryPort
{
    private static readonly UTF8Encoding Utf8Bom = new(encoderShouldEmitUTF8Identifier: true);
    private static readonly UTF8Encoding StrictUtf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly Regex ArchiveStampRegex = new(@"^(\d{8}_\d{6})(?:_|$)", RegexOptions.Compiled);

    public sealed record AuditRow(
        string Timestamp, int Turn, int Seat, int Count, int DistinctBattles, string ResultLabel, string Source);

    public sealed record AuditSummary(
        int Logs, int AffectedRuns, Dictionary<(string Kind, bool Success), int> OrderCounts,
        Dictionary<string, int> SnapshotOverlap, List<AuditRow> Rows);

    private static IEnumerable<JsonElement> ReadRecords(string path)
    {
        byte[] raw = File.ReadAllBytes(path);
        int offset = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF ? 3 : 0;
        string content = StrictUtf8NoBom.GetString(raw, offset, raw.Length - offset);
        foreach (string line in content.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            yield return doc.RootElement.Clone();
        }
    }

    public static string ArchiveTimestamp(string dirPath)
    {
        string name = Path.GetFileName(dirPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var m = ArchiveStampRegex.Match(name);
        return m.Success ? m.Groups[1].Value : "undated";
    }

    private static bool IsTruthyBattle(JsonElement? battle)
    {
        if (battle == null) return false;
        return battle.Value.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined or JsonValueKind.False => false,
            JsonValueKind.True => true,
            JsonValueKind.String => !string.IsNullOrEmpty(battle.Value.GetString()),
            JsonValueKind.Number => battle.Value.TryGetDouble(out double d) ? d != 0.0 : battle.Value.GetRawText().TrimStart('-') is not ("0" or "0.0"),
            JsonValueKind.Array => battle.Value.GetArrayLength() > 0,
            JsonValueKind.Object => battle.Value.EnumerateObject().Any(),
            _ => false
        };
    }

    private static string PyStr(JsonElement? el)
    {
        if (el == null || el.Value.ValueKind == JsonValueKind.Null) return "None";
        return el.Value.ValueKind switch
        {
            JsonValueKind.String => el.Value.GetString() ?? "",
            JsonValueKind.True => "True",
            JsonValueKind.False => "False",
            JsonValueKind.Number => FormatPyNumber(el.Value),
            _ => el.Value.GetRawText()
        };
    }

    private static string FormatPyNumber(JsonElement el)
    {
        string raw = el.GetRawText();
        if (raw.IndexOfAny(new[] { '.', 'e', 'E' }) >= 0 && el.TryGetDouble(out double d) && double.IsFinite(d))
        {
            string s = d.ToString("G17", CultureInfo.InvariantCulture);
            return s.IndexOfAny(new[] { '.', 'E', 'e' }) >= 0 ? s : s + ".0";
        }
        return raw;
    }

    private static bool TryReadExactInt64(JsonElement el, out long value)
    {
        value = 0L;
        if (el.ValueKind != JsonValueKind.Number) return false;
        string raw = el.GetRawText();
        return raw.IndexOfAny(new[] { '.', 'e', 'E' }) < 0 && el.TryGetInt64(out value);
    }

    private static int ReadInt(JsonElement obj, string key)
    {
        if (!obj.TryGetProperty(key, out var prop))
            throw new InvalidDataException($"Missing integer property: {key}");
        return prop.ValueKind switch
        {
            JsonValueKind.Number => prop.GetInt32(),
            JsonValueKind.String => int.Parse(prop.GetString()!, CultureInfo.InvariantCulture),
            _ => throw new InvalidDataException($"Invalid integer property: {key}")
        };
    }

    public static string Attributed(string runDir, int turn, int seat, JsonElement? battle)
    {
        if (!IsTruthyBattle(battle) || turn < 0 || seat < 0)
            return "No matching turn snapshot";
        string frame = Path.Combine(runDir, "turns", $"turn_{turn:D4}", $"empire_{seat}", "human_view.json.gz");
        if (!File.Exists(frame))
            return "No matching turn snapshot";
        using var fs = File.OpenRead(frame);
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        using var doc = JsonDocument.Parse(gz);
        var view = doc.RootElement;
        var meta = view.GetProperty("Meta");
        if (!meta.TryGetProperty("Turn", out var mTurnEl) || !TryReadExactInt64(mTurnEl, out long mTurn) || mTurn != turn ||
            !meta.TryGetProperty("EmpireIndex", out var mSeatEl) || !TryReadExactInt64(mSeatEl, out long mSeat) || mSeat != seat)
            return "Snapshot identity mismatch";
        string target = PyStr(battle);
        foreach (var row in view.GetProperty("Military").GetProperty("ActiveBattles").EnumerateArray())
        {
            JsonElement? guid = row.TryGetProperty("BattleGuid", out var gp) ? gp : null;
            if (!string.Equals(PyStr(guid), target, StringComparison.Ordinal)) continue;
            if (!row.TryGetProperty("AttackerEmpireIndex", out var aEl) || !TryReadExactInt64(aEl, out long attacker) ||
                !row.TryGetProperty("DefenderEmpireIndex", out var dEl) || !TryReadExactInt64(dEl, out long defender))
                continue;
            if (seat != attacker && seat != defender)
                return "Seat is neither the primary attacker nor defender";
            long n = 0L;
            if (meta.TryGetProperty("NumberOfMajorEmpires", out var np))
                TryReadExactInt64(np, out n);
            if (n > 0 && Math.Min(attacker, defender) >= 0)
                return Math.Max(attacker, defender) < n ? "Both sides are major empires" : "Includes a non-major empire";
        }
        return "No matching battle in the turn snapshot";
    }

    public static AuditSummary Audit(string rootDir, string outputCsv, TextWriter? logOut = null)
    {
        var writerOut = logOut ?? Console.Out;
        var rows = new List<AuditRow>();
        var totals = new Dictionary<(string Kind, bool Success), int>();
        var overlap = new Dictionary<string, int>(StringComparer.Ordinal);
        var runs = Directory.Exists(rootDir)
            ? Directory.EnumerateDirectories(rootDir)
                .Select(d => Path.Combine(d, "action_audit.jsonl"))
                .Where(File.Exists)
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList()
            : new List<string>();

        foreach (string logPath in runs)
        {
            string runDir = Path.GetDirectoryName(logPath)!;
            var groups = new Dictionary<(int Turn, int Seat, bool Success, string Source), List<string>>();
            foreach (var action in ReadRecords(logPath))
            {
                if (!action.TryGetProperty("OrderType", out var op) || op.ValueKind != JsonValueKind.String)
                    continue;
                string? order = op.GetString();
                if (order is not ("OrderBattleInstantResolve" or "OrderBattleSetInstantResolve"))
                    continue;
                string kind = order == "OrderBattleInstantResolve" ? "Forced resolution" : "Seat preference";
                bool success = action.TryGetProperty("Succeeded", out var sp) && sp.ValueKind == JsonValueKind.True;
                var tk = (kind, success);
                totals[tk] = totals.TryGetValue(tk, out int cur) ? cur + 1 : 1;
                if (kind != "Forced resolution") continue;

                int turn = ReadInt(action, "Turn");
                int seat = ReadInt(action, "EmpireIndex");
                JsonElement? battle = null;
                if (action.TryGetProperty("Parameters", out var parms) && parms.ValueKind == JsonValueKind.Object &&
                    parms.TryGetProperty("battleGuid", out var bg))
                    battle = bg;

                string source = Attributed(runDir, turn, seat, battle);
                var gk = (turn, seat, success, source);
                if (!groups.TryGetValue(gk, out var ids))
                    groups[gk] = ids = new List<string>();
                ids.Add(PyStr(battle));
            }

            string stamp = ArchiveTimestamp(runDir);
            foreach (var kv in groups
                .OrderBy(p => p.Key.Turn)
                .ThenBy(p => p.Key.Seat)
                .ThenBy(p => p.Key.Success)
                .ThenBy(p => p.Key.Source, StringComparer.Ordinal))
            {
                int distinct = kv.Value.Distinct(StringComparer.Ordinal).Count();
                rows.Add(new AuditRow(stamp, kv.Key.Turn, kv.Key.Seat, kv.Value.Count, distinct,
                    kv.Key.Success ? "Success" : "Unconfirmed", kv.Key.Source));
                overlap[kv.Key.Source] = overlap.TryGetValue(kv.Key.Source, out int ov) ? ov + kv.Value.Count : kv.Value.Count;
            }
        }

        string? outDir = Path.GetDirectoryName(Path.GetFullPath(outputCsv));
        if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
        using (var fs = new FileStream(outputCsv, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var sw = new StreamWriter(fs, Utf8Bom) { NewLine = "\r\n" })
        {
            sw.WriteLine("RunTimestamp,Turn,Seat,ForcedResolutionRecords,DistinctBattlesInRow,RecordedResult,SameSeatTurnSnapshotCheck");
            foreach (var r in rows)
                sw.WriteLine(string.Join(",", CsvEsc(r.Timestamp), r.Turn, r.Seat, r.Count, r.DistinctBattles,
                    CsvEsc(r.ResultLabel), CsvEsc(r.Source)));
        }

        int affected = rows.Select(r => r.Timestamp).Distinct(StringComparer.Ordinal).Count();
        writerOut.WriteLine($"logs {runs.Count} affected runs {affected}");
        writerOut.WriteLine("recorded order counts " + string.Join(", ", totals.Select(kv => $"('{kv.Key.Kind}', {kv.Key.Success}): {kv.Value}")));
        writerOut.WriteLine("snapshot overlap " + string.Join(", ", overlap.Select(kv => $"'{kv.Key}': {kv.Value}")));
        return new AuditSummary(runs.Count, affected, totals, overlap, rows);
    }

    private static string CsvEsc(string s) =>
        s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    public static int RunCli(string[] args)
    {
        if (args.Length >= 1 && args[0] == "--self-test")
            return RunSelfTest(args.Length >= 2 ? args[1] : Directory.GetCurrentDirectory());
        if (args.Length != 2)
        {
            Console.Error.WriteLine("WarHistoryPort <runsDir> <outputCsv>");
            return 2;
        }
        try
        {
            Audit(args[0], args[1]);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or FormatException or OverflowException or DecoderFallbackException)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }
    }

    public static int RunSelfTest(string repoRoot)
    {
        static void Check(bool ok, string msg) { if (!ok) throw new InvalidOperationException("WarHistoryPort self-test failed: " + msg); }
        static void WriteGz(string path, string json)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var fs = File.Create(path);
            using var gz = new GZipStream(fs, CompressionLevel.Fastest);
            byte[] data = Encoding.UTF8.GetBytes(json);
            gz.Write(data, 0, data.Length);
        }

        Check(ArchiveTimestamp("/tmp/20261220_010203_run") == "20261220_010203", "dated prefix");
        Check(ArchiveTimestamp("/tmp/20261220_010203") == "20261220_010203", "exact stamp");
        Check(ArchiveTimestamp("/tmp/manual_run") == "undated", "undated fallback");

        string tmp = Path.Combine(Path.GetTempPath(), "war_history_port_" + Guid.NewGuid().ToString("N"));
        try
        {
            string run = Path.Combine(tmp, "20261220_120000_match");
            Directory.CreateDirectory(run);
            File.WriteAllText(Path.Combine(run, "action_audit.jsonl"), string.Join("\n", new[]
            {
                "{\"OrderType\":\"OrderBattleInstantResolve\",\"Turn\":5,\"EmpireIndex\":0,\"Succeeded\":true,\"Parameters\":{\"battleGuid\":101,\"secret\":\"DO_NOT_ECHO\"}}",
                "{\"OrderType\":\"OrderBattleInstantResolve\",\"Turn\":5,\"EmpireIndex\":0,\"Succeeded\":true,\"Parameters\":{\"battleGuid\":102}}",
                "{\"OrderType\":\"OrderBattleInstantResolve\",\"Turn\":5,\"EmpireIndex\":0,\"Succeeded\":false,\"Parameters\":{\"battleGuid\":103}}",
                "{\"OrderType\":\"OrderBattleInstantResolve\",\"Turn\":5,\"EmpireIndex\":0,\"Succeeded\":false,\"Parameters\":{\"battleGuid\":104}}",
                "{\"OrderType\":\"OrderBattleInstantResolve\",\"Turn\":5,\"EmpireIndex\":0,\"Succeeded\":false,\"Parameters\":{\"battleGuid\":0}}",
                "{\"OrderType\":\"OrderBattleSetInstantResolve\",\"Turn\":5,\"EmpireIndex\":0,\"Succeeded\":true}",
                "{\"OrderType\":\"OrderEndTurn\",\"Turn\":5,\"EmpireIndex\":0,\"Succeeded\":true}"
            }), Utf8Bom);
            string snap = "{\"Meta\":{\"Turn\":5,\"EmpireIndex\":0,\"NumberOfMajorEmpires\":2},\"Military\":{\"ActiveBattles\":[" +
                "{\"BattleGuid\":101,\"AttackerEmpireIndex\":0,\"DefenderEmpireIndex\":1}," +
                "{\"BattleGuid\":102,\"AttackerEmpireIndex\":0,\"DefenderEmpireIndex\":3}," +
                "{\"BattleGuid\":103,\"AttackerEmpireIndex\":1,\"DefenderEmpireIndex\":2}]}}";
            WriteGz(Path.Combine(run, "turns", "turn_0005", "empire_0", "human_view.json.gz"), snap);

            string outCsv = Path.Combine(tmp, "out.csv");
            using var log = new StringWriter();
            var summary = Audit(tmp, outCsv, log);
            Check(summary.Logs == 1 && summary.AffectedRuns == 1, "run counts");
            Check(summary.OrderCounts[("Forced resolution", true)] == 2 && summary.OrderCounts[("Forced resolution", false)] == 3 &&
                  summary.OrderCounts[("Seat preference", true)] == 1, "order totals");
            Check(summary.SnapshotOverlap["Both sides are major empires"] == 1 &&
                  summary.SnapshotOverlap["Includes a non-major empire"] == 1 &&
                  summary.SnapshotOverlap["Seat is neither the primary attacker nor defender"] == 1 &&
                  summary.SnapshotOverlap["No matching battle in the turn snapshot"] == 1 &&
                  summary.SnapshotOverlap["No matching turn snapshot"] == 1, "snapshot overlap");
            byte[] csvBytes = File.ReadAllBytes(outCsv);
            Check(csvBytes.Length >= 3 && csvBytes[0] == 0xEF && csvBytes[1] == 0xBB && csvBytes[2] == 0xBF, "utf8 bom");
            string csvText = Encoding.UTF8.GetString(csvBytes);
            Check(csvText.Contains("RunTimestamp,Turn,Seat,ForcedResolutionRecords,DistinctBattlesInRow,RecordedResult,SameSeatTurnSnapshotCheck", StringComparison.Ordinal), "header");
            Check(!csvText.Contains("DO_NOT_ECHO", StringComparison.Ordinal), "no arg leakage");
            _ = repoRoot;
            return 0;
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }
}
