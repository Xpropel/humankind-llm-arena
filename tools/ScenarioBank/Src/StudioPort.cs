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

    private static readonly Regex LegacyAreaRegex = new(@"\AE[0-9] [\u4e00-\u9fff]{2,16}\z", RegexOptions.Compiled);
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

    // Keep the old report grammar. Only known field names are valid in new English reports.
    // Translate on the editor copy so the report and its fingerprints remain untouched.
    private static JsonNode DisplayArea(JsonNode? node)
    {
        if (!ScenarioJson.IsStr(node, out string area) || area.Length < 4 || area[0] != 'E' ||
            area[1] < '0' || area[1] > '9' || area[2] != ' ')
            throw new InvalidDataException("Invalid repeatability field.");
        string name = area[3..];
        if (name == RepeatsPort.OtherArea || RepeatsPort.Labels.Values.Contains(name, StringComparer.Ordinal))
            return JsonValue.Create(area)!;
        if (!LegacyAreaRegex.IsMatch(area))
            throw new InvalidDataException("Invalid repeatability field.");
        string? key = name switch
        {
            "\u5730\u56fe" => "MapDigest",
            "\u63a2\u7d22\u8303\u56f4" => "Discovered",
            "\u53ef\u89c1\u683c\u6570" => "Visible",
            "\u5df1\u65b9\u519b\u961f" => "Armies",
            "\u5df1\u65b9\u7a7a\u519b" => "Squadrons",
            "\u6218\u6597" => "Battles",
            "\u56f4\u57ce" => "Sieges",
            "\u6218\u4e89" => "Wars",
            "\u4e0d\u6ee1" => "Grievances",
            "\u8981\u6c42" => "Demands",
            "\u548c\u8c08" => "PeaceOffers",
            "\u5916\u4ea4\u5173\u7cfb" => "Relations",
            "\u53ef\u89c1\u7684\u5176\u4ed6\u519b\u961f" => "Decisions.OtherArmies",
            "\u884c\u52a8\u8ba1\u65f6" => "Decisions.ActionClocks",
            "\u8fb9\u754c" => "Decisions.Borders",
            "\u72ec\u7acb\u6c11\u65cf" => "Decisions.Peoples",
            "\u9886\u571f\u5f52\u5c5e" => "Decisions.Organized",
            "\u4e8b\u4ef6" => "Decisions.Events",
            "\u6e17\u900f\u4e8b\u4ef6" => "Decisions.Osmosis",
            "\u534f\u8bae" => "Decisions.Proposals",
            "\u8d60\u793c" => "Decisions.Gifts",
            "\u8bae\u4f1a" => "Decisions.Congress",
            "\u5408\u540c" => "Decisions.Contracts",
            "\u8d44\u6e90\u4f7f\u7528\u6743" => "Access",
            "\u56fd\u5e93" => "MoneyStock",
            "\u5f71\u54cd\u529b" => "InfluenceStock",
            "\u51c0\u6536\u5165" => "MoneyNet",
            "\u5f71\u54cd\u529b\u51c0\u589e" => "InfluenceNet",
            "\u79d1\u7814\u4ea7\u51fa" => "ResearchNet",
            "\u805a\u843d" => "Cities",
            "\u79d1\u7814" => "Science",
            "\u65f6\u4ee3\u661f" => "Stars",
            "\u5e02\u653f" => "Civics",
            "\u5b97\u6559" => "Faith",
            "\u540d\u671b" => "OwnFame",
            "\u5b58\u6d3b" => "IsAlive",
            "\u5168\u7403\u6c61\u67d3" => "GlobalPollutionStock",
            "\u672c\u56fd\u6c61\u67d3" => "EmpirePollutionStock",
            "\u65f6\u4ee3" => "CurrentEraIndex",
            "\u6587\u5316" => "CurrentFactionName",
            "\u57ce\u5e02\u6570\u91cf" => "CityCounts",
            "\u57ce\u5e02\u4e0a\u9650\u5360\u7528" => "CityCountingTowardCap",
            _ => null
        };
        return JsonValue.Create(area[..3] + (key == null ? RepeatsPort.OtherArea : RepeatsPort.Labels[key]))!;
    }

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

            if (!ScenarioJson.SameJson(r["Turn"], row["SourceTurn"]) ||
                rSha == null || rowSha == null || rSha != rowSha.ToLowerInvariant() ||
                !ScenarioJson.SameJson(ScenarioJson.Prop(r, "Fingerprint"), ScenarioJson.Prop(row, "Fingerprint")) ||
                !ScenarioJson.IsExactInt(r["Loads"], out long loads) ||
                !ScenarioJson.IsExactInt(r["Variants"], out long variants) || variants < 1 || variants > loads ||
                !ScenarioJson.IsExactInt(r["Equal"], out long equal) || equal < 1 || equal > loads ||
                !ScenarioJson.IsExactInt(r["Blocked"], out long blocked) || blocked < 0 || blocked >= loads ||
                ((variants == 1) != (equal == loads)) || areas == null)
                throw new InvalidDataException("inconsistent repeatability statistics");
            row["Replication"] = new JsonObject
            {
                ["Loads"] = loads, ["Equal"] = equal, ["Variants"] = variants,
                ["Blocked"] = blocked, ["ChangeAreas"] = new JsonArray(areas.Select(DisplayArea).ToArray())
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
                ["Schema"] = 1, ["Scope"] = "operator", ["ResourceLabels"] = new JsonObject { ["Iron"] = "\u94c1" },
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
            ScenarioJson.Check(html.Contains("<html lang=\"en\">", StringComparison.Ordinal) &&
                html.Contains("Find a start by handoff goals", StringComparison.Ordinal) &&
                html.Contains("Enter a valid handoff turn.", StringComparison.Ordinal) &&
                html.Contains("Export plan", StringComparison.Ordinal), "Editor and goal search use English");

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
