using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/studio.py (compiles a private offline scenario editor HTML
/// from a validated local catalog, optional presets, and repeatability statistics).
/// </summary>
public static class StudioPort
{
    public static readonly string[] SourceKeys = { "SourceTitle", "SourceTurn", "SourceFile", "SourceSha256" };
    public static readonly HashSet<string> PlanKeys = new(StringComparer.Ordinal)
    {
        "SourceTitle", "SourceTurn", "SourceFile", "SourceSha256",
        "TargetTurn", "SeatCount", "CheckpointTitle", "TimeoutSeconds",
        "BeforeHandoff", "AtHandoff", "Require", "ExpectedFingerprint", "Stocks", "Players"
    };
    public static readonly HashSet<string> SeatKeys = new(StringComparer.Ordinal)
    {
        "FixedPointScale", "Seat", "Alive", "Era", "Culture", "CultureHistory", "CultureLabel", "Choices",
        "Money", "Influence", "Trade", "Reductions", "Fame", "Cities", "Armies", "Access", "Wars",
        "WarStatusComplete", "Battles", "Sieges", "Squadrons", "Aircraft", "Researched", "Airfields",
        "Abilities", "Peers", "Orders", "Controlled", "Occupied", "Captured", "DirectWars", "LinkedWars",
        "DebtChoices", "IncomingSurrenders", "Developments", "PeaceOffers", "PeaceDrafts", "Declarations",
        "VisibleArmies", "Skirmish", "MultiBattle", "MultipleWars", "Narrative", "Osmosis", "EraStars",
        "IncomingDemands", "IncomingProposals", "CampRequests", "PublicDebt", "Population", "MoneyNet",
        "InfluenceNet", "Contracts"
    };

    private static readonly Regex AreaRegex = new(@"\AE[0-9] [\u4e00-\u9fff]{2,16}\z", RegexOptions.Compiled);
    private static readonly Regex Hex64 = new("\\A[A-Fa-f0-9]{64}\\z", RegexOptions.Compiled);
    private static readonly Regex SecretJsonRegex = new("(?i)\"(?:api[_-]?key|password|baseurl|endpoint|token|authorization)\"\\s*:|sk-[0-9a-zA-Z]{16,}", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions HtmlOpts = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string SafeJson(JsonNode value) =>
        value.ToJsonString(HtmlOpts)
            .Replace("&", "\\u0026", StringComparison.Ordinal)
            .Replace("<", "\\u003c", StringComparison.Ordinal)
            .Replace(">", "\\u003e", StringComparison.Ordinal)
            .Replace("\u2028", "\\u2028", StringComparison.Ordinal)
            .Replace("\u2029", "\\u2029", StringComparison.Ordinal);

    public static void AttachRepeats(JsonArray rows, JsonObject doc)
    {
        JsonArray results = ScenarioJson.GetArr(doc, "Rows") ?? new JsonArray();
        if (ScenarioJson.GetStrOrNull(doc, "Scope") != "operator" ||
            !ScenarioJson.IsExactInt(doc["FingerprintVersion"], out long fpv) || fpv != BankPort.FingerprintVersion ||
            results.Count != rows.Count)
            throw new InvalidDataException("a matching repeatability report is required");
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i] is not JsonObject row || results[i] is not JsonObject r)
                throw new InvalidDataException("inconsistent repeatability statistics");
            string? rSha = ScenarioJson.GetStrOrNull(r, "SourceSha256");
            string? rowSha = ScenarioJson.GetStrOrNull(row, "SourceSha256");
            JsonArray? areas = ScenarioJson.GetArr(r, "ChangeAreas");
            bool areasOk = areas != null && areas.All(x => ScenarioJson.IsStr(x, out string s) && AreaRegex.IsMatch(s));
            if (!ScenarioJson.SameJson(r["Turn"], row["SourceTurn"]) ||
                rSha == null || rowSha == null || rSha != rowSha.ToLowerInvariant() ||
                !ScenarioJson.SameJson(ScenarioJson.Prop(r, "Fingerprint"), ScenarioJson.Prop(row, "Fingerprint")) ||
                !ScenarioJson.IsExactInt(r["Loads"], out long loads) ||
                !ScenarioJson.IsExactInt(r["Variants"], out long variants) || variants < 1 || variants > loads ||
                !ScenarioJson.IsExactInt(r["Equal"], out long equal) || equal < 1 || equal > loads ||
                !ScenarioJson.IsExactInt(r["Blocked"], out long blocked) || blocked < 0 || blocked >= loads ||
                ((variants == 1) != (equal == loads)) || !areasOk)
                throw new InvalidDataException("inconsistent repeatability statistics");
            row["Replication"] = new JsonObject
            {
                ["Loads"] = loads, ["Equal"] = equal, ["Variants"] = variants,
                ["Blocked"] = blocked, ["ChangeAreas"] = areas!.DeepClone()
            };
        }
    }

    public static JsonObject Prepare(string indexPath, string? presetsDir = null)
    {
        JsonObject catalog = ScenarioJson.ReadStrictObject(indexPath, rejectDuplicateKeys: false);
        JsonArray? rawRows = ScenarioJson.GetArr(catalog, "Rows");
        if (!ScenarioJson.IsExactInt(catalog["Schema"], out long sc) || sc != 1 ||
            ScenarioJson.GetStrOrNull(catalog, "Scope") != "operator" ||
            rawRows == null || rawRows.Count == 0)
            throw new InvalidDataException("unrecognized operator catalog");

        string bank = Path.GetFullPath(Path.GetDirectoryName(Path.GetFullPath(indexPath))!);
        string bankReal = ResolveNoSymlinkPath(bank, bank);
        string ResolveSource(JsonObject row, string baseDir)
        {
            string rel = ScenarioJson.GetStrOrNull(row, "SourceFile") ?? throw new InvalidDataException("missing SourceFile");
            string full = Path.GetFullPath(Path.Combine(baseDir, rel));
            string fullReal = ResolveNoSymlinkPath(full, bankReal);
            StringComparison cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            string sepBank = bankReal.EndsWith(Path.DirectorySeparatorChar) ? bankReal : bankReal + Path.DirectorySeparatorChar;
            bool inside = fullReal.StartsWith(sepBank, cmp);
            string? title = ScenarioJson.GetStrOrNull(row, "SourceTitle");
            string? sha = ScenarioJson.GetStrOrNull(row, "SourceSha256");
            if (!inside || !fullReal.EndsWith(".ctr", StringComparison.OrdinalIgnoreCase) ||
                !ScenarioJson.IsExactInt(row["SourceTurn"], out long turn) ||
                title == null || sha == null ||
                BankPort.ArchiveInfo(fullReal) != ((int)turn, title, sha.ToLowerInvariant()))
                throw new InvalidDataException($"changed or misplaced source for turn {ScenarioJson.Prop(row, "SourceTurn")}");
            return fullReal;
        }

        var rowsOut = new JsonArray();
        var presetsOut = new JsonArray();
        var seen = new HashSet<long>();
        var ordered = rawRows.OfType<JsonObject>()
            .OrderBy(x => ScenarioJson.IsExactInt(x["SourceTurn"], out long t) ? t : 0L).ToList();
        foreach (JsonObject row in ordered)
        {
            long turn = ScenarioJson.IsExactInt(row["SourceTurn"], out long tv) ? tv : (0L - 1L);
            JsonArray seats = ScenarioJson.GetArr(row, "Seats") ?? new JsonArray();
            var seatIds = seats.OfType<JsonObject>()
                .Select(s => ScenarioJson.IsExactInt(s["Seat"], out long si) ? si : (0L - 1L)).ToList();
            if (turn < 0 || !seen.Add(turn) || !seatIds.SequenceEqual(Enumerable.Range(0, seats.Count).Select(i => (long)i)))
                throw new InvalidDataException("duplicate source turn or ambiguous player group");

            string srcFull = ResolveSource(row, bank);
            var keptSeats = new JsonArray();
            foreach (JsonObject s in seats.OfType<JsonObject>())
            {
                var ks = new JsonObject();
                foreach (var kv in s) if (SeatKeys.Contains(kv.Key)) ks[kv.Key] = ScenarioJson.CloneOrNull(kv.Value);
                keptSeats.Add(ks);
            }
            var sel = new JsonObject
            {
                ["SourceTitle"] = ScenarioJson.CloneOrNull(row["SourceTitle"]),
                ["SourceTurn"] = ScenarioJson.CloneOrNull(row["SourceTurn"]),
                ["SourceFile"] = srcFull,
                ["SourceSha256"] = ScenarioJson.CloneOrNull(row["SourceSha256"]),
                ["Seats"] = keptSeats
            };
            if (ScenarioJson.GetBoolOrFalse(row, "Verified"))
            {
                string? fp = ScenarioJson.GetStrOrNull(row, "Fingerprint");
                if (fp == null || !Hex64.IsMatch(fp))
                    throw new InvalidDataException("missing capture fingerprint");
                sel["Fingerprint"] = fp;
            }
            rowsOut.Add(sel);
        }

        if (!string.IsNullOrEmpty(presetsDir) && Directory.Exists(presetsDir))
        {
            foreach (string file in Directory.EnumerateFiles(presetsDir, "T*.json").OrderBy(p => p, StringComparer.Ordinal))
            {
                if (file.EndsWith(".operator.json", StringComparison.Ordinal)) continue;
                JsonObject plan = ScenarioJson.ReadStrictObject(file, rejectDuplicateKeys: false);
                long pTurn = ScenarioJson.IsExactInt(plan["SourceTurn"], out long pt) ? pt : (0L - 1L);
                if (plan.Any(kv => !PlanKeys.Contains(kv.Key)) || !seen.Contains(pTurn))
                    throw new InvalidDataException("only include local catalog-based plans in the preset directory");
                JsonObject expected = rowsOut.OfType<JsonObject>().First(r => ScenarioJson.IsExactInt(r["SourceTurn"], out long rt) && rt == pTurn);
                string? pSha = ScenarioJson.GetStrOrNull(plan, "SourceSha256");
                string? eSha = ScenarioJson.GetStrOrNull(expected, "SourceSha256");
                if (pSha == null || eSha == null || !string.Equals(pSha, eSha, StringComparison.OrdinalIgnoreCase)) continue;
                if (plan.ContainsKey("CheckpointTitle")) continue;
                if (SecretJsonRegex.IsMatch(SafeJson(plan)))
                    throw new InvalidDataException("a plan contains provider configuration");
                plan["SourceFile"] = ResolveSource(plan, Path.GetDirectoryName(Path.GetFullPath(file))!);
                presetsOut.Add(new JsonObject { ["name"] = Path.GetFileNameWithoutExtension(file), ["plan"] = plan });
            }
        }

        string repeatsPath = Path.Combine(bank, "repeats.json");
        if (File.Exists(repeatsPath))
            AttachRepeats(rowsOut, ScenarioJson.ReadStrictObject(repeatsPath, rejectDuplicateKeys: false));

        var data = new JsonObject
        {
            ["rows"] = rowsOut,
            ["presets"] = presetsOut,
            ["resources"] = ScenarioJson.CloneOrNull(ScenarioJson.Prop(catalog, "ResourceLabels")) ?? new JsonObject()
        };
        if (rowsOut.OfType<JsonObject>().All(r => r.ContainsKey("Fingerprint")))
        {
            var sb = new StringBuilder();
            foreach (JsonObject r in rowsOut.OfType<JsonObject>())
                sb.Append(ScenarioJson.Prop(r, "SourceTurn")).Append(' ')
                  .Append((ScenarioJson.GetStrOrNull(r, "SourceSha256") ?? string.Empty).ToLowerInvariant()).Append('\n');
            data["seriesKey"] = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(sb.ToString()))).ToLowerInvariant().Substring(0, 24);
        }
        return data;
    }

    public static string CompilePage(JsonObject data, string sbDir)
    {
        string template = File.ReadAllText(Path.Combine(sbDir, "editor.html"), ScenarioJson.Utf8NoBom);
        (string Key, string File)[] slots =
        {
            ("/* LAB_STYLE */", "editor.css"),
            ("/* LAB_GOODS */", "resource_labels.js"),
            ("/* LAB_PLANNER */", "goal_search.js"),
            ("/* LAB_LOGIC */", "editor.js")
        };
        foreach (var (key, file) in slots)
        {
            if (CountOccurrences(template, key) != 1) throw new InvalidDataException("incomplete template");
            template = template.Replace(key, File.ReadAllText(Path.Combine(sbDir, file), ScenarioJson.Utf8NoBom), StringComparison.Ordinal);
        }
        if (CountOccurrences(template, "<!-- LAB_DATA -->") != 1) throw new InvalidDataException("missing catalog slot");
        return template.Replace("<!-- LAB_DATA -->", SafeJson(data), StringComparison.Ordinal);
    }

    private static string ResolveNoSymlinkPath(string path, string stopRoot)
    {
        string full = Path.GetFullPath(path);
        StringComparison cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string cur = full;
        while (!string.IsNullOrEmpty(cur))
        {
            if (File.Exists(cur) || Directory.Exists(cur))
                ScenarioJson.NoSymlink(cur);
            if (string.Equals(cur.TrimEnd(Path.DirectorySeparatorChar), stopRoot.TrimEnd(Path.DirectorySeparatorChar), cmp))
                break;
            string? parent = Path.GetDirectoryName(cur);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, cur, cmp))
                break;
            cur = parent;
        }
        return full;
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0, idx = 0;
        while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0) { count++; idx += needle.Length; }
        return count;
    }

    public static int RunSelfTest(string repoRoot)
    {
        string escaped = SafeJson(new JsonObject { ["x"] = "<&>\u2028\u2029" });
        ScenarioJson.Check(escaped.Contains("\\u003c\\u0026\\u003e\\u2028\\u2029", StringComparison.Ordinal), "SafeJson HTML/LS/PS escaping");

        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_studio_");
        Directory.CreateDirectory(tmp);
        try
        {
            string save = Path.Combine(tmp, "auto-save 20.ctr");
            PairPort.WriteSyntheticSave(save, 20, "auto-save 20");
            string sha = BankPort.ArchiveInfo(save).Sha256Lower;
            string fp = new string('C', 64);
            var catalog = new JsonObject
            {
                ["Schema"] = 1, ["Scope"] = "operator", ["ResourceLabels"] = new JsonObject { ["Iron"] = "铁" },
                ["Rows"] = new JsonArray(new JsonObject
                {
                    ["SourceTitle"] = "auto-save 20", ["SourceTurn"] = 20, ["SourceFile"] = "auto-save 20.ctr",
                    ["SourceSha256"] = sha, ["Verified"] = true, ["Fingerprint"] = fp,
                    ["Seats"] = new JsonArray(new JsonObject { ["Seat"] = 0, ["Era"] = 1, ["SecretField"] = "strip" })
                })
            };
            string idxPath = Path.Combine(tmp, "index.json");
            ScenarioJson.WriteJsonNew(idxPath, catalog);
            var repeats = new JsonObject
            {
                ["Scope"] = "operator", ["FingerprintVersion"] = BankPort.FingerprintVersion,
                ["Rows"] = new JsonArray(new JsonObject
                {
                    ["Turn"] = 20, ["SourceSha256"] = sha, ["Fingerprint"] = fp,
                    ["Loads"] = 2, ["Equal"] = 2, ["Variants"] = 1, ["Blocked"] = 0, ["ChangeAreas"] = new JsonArray()
                })
            };
            ScenarioJson.WriteJsonNew(Path.Combine(tmp, "repeats.json"), repeats);
            string presetsDir = Path.Combine(tmp, "presets");
            Directory.CreateDirectory(presetsDir);
            ScenarioJson.WriteJsonNew(Path.Combine(presetsDir, "T020_good.json"), new JsonObject
            {
                ["SourceTitle"] = "auto-save 20", ["SourceTurn"] = 20, ["TargetTurn"] = 20,
                ["SourceFile"] = Path.Combine("..", "auto-save 20.ctr"), ["SourceSha256"] = sha, ["SeatCount"] = 1
            });

            JsonObject data = Prepare(idxPath, presetsDir);
            ScenarioJson.Check(ScenarioJson.GetStrOrNull(data, "seriesKey")?.Length == 24, "seriesKey computed");
            ScenarioJson.Check((ScenarioJson.GetArr(data, "presets") is JsonArray pa && pa.Count == 1), "preset included");
            ScenarioJson.Check(!data.ToJsonString().Contains("SecretField", StringComparison.Ordinal), "seat fields filtered");
            string html = CompilePage(data, Path.Combine(repoRoot, "tools", "ScenarioBank"));
            ScenarioJson.Check(!html.Contains("<!-- LAB_DATA -->", StringComparison.Ordinal) && html.Contains("auto-save 20", StringComparison.Ordinal), "CompilePage embeds catalog");

            string badPreset = Path.Combine(presetsDir, "T020_bad.json");
            ScenarioJson.WriteJsonNew(badPreset, new JsonObject
            {
                ["SourceTitle"] = "auto-save 20", ["SourceTurn"] = 20, ["SourceFile"] = Path.Combine("..", "auto-save 20.ctr"),
                ["SourceSha256"] = sha, ["Players"] = new JsonObject { ["token"] = "nope" }
            });
            bool secretRejected = false;
            try { Prepare(idxPath, presetsDir); } catch (InvalidDataException) { secretRejected = true; }
            ScenarioJson.Check(secretRejected, "preset secret rejected");
            Console.WriteLine("StudioPort self-test: 5/5 passed");
            return 0;
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
    }
}
