using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/outcomes.py.
/// Compares verified scenario outcomes offline without exporting player histories or prompts.
/// </summary>
public static class OutcomesPort
{
    public const int FingerprintVersionMax = 14;
    private const string BankruptEffect = "GameEffect_MajorEmpire_Bankrupt";
    private static readonly Regex Hex64 = new(@"\A[0-9A-F]{64}\z", RegexOptions.Compiled);
    private static readonly Regex SemVer = new(@"\A[0-9]+\.[0-9]+\.[0-9]+\z", RegexOptions.Compiled);

    public static decimal? SignedDiff(double? after, double? before)
    {
        if (!after.HasValue || !before.HasValue) return null;
        return ToDec(after.Value) - ToDec(before.Value);
    }

    public static bool ReadableFingerprint(int value, int minimum = 4) => value >= minimum && value <= FingerprintVersionMax;

    public static bool SeedHidden(JsonObject meta)
    {
        if (!meta.TryGetPropertyValue("WorldSeed", out var seedNode)) return false;
        if (seedNode == null) return true;
        if (meta.TryGetPropertyValue("BridgeVersion", out var verNode) && verNode != null)
        {
            if (verNode is not JsonValue sv || !sv.TryGetValue<string>(out var ver) || !SemVer.IsMatch(ver)) return false;
            var parts = ver.Split('.').Select(int.Parse).ToArray();
            if (parts[0] > 0 || (parts[0] == 0 && (parts[1] > 6 || (parts[1] == 6 && parts[2] >= 17)))) return false;
        }
        return IsStrictInt(seedNode, out int v) && v == 0;
    }

    public static double? Reading(JsonObject? row, string key, string? exactKey = null)
    {
        if (row == null) return null;
        string k1 = exactKey ?? (key + "Exact");
        if (row.TryGetPropertyValue(k1, out var n1) && n1 != null)
            return TryFiniteDouble(n1, out double d1) ? d1 : throw new InvalidDataException("Invalid exact number: " + k1);
        if (row.TryGetPropertyValue(key, out var n2) && n2 != null)
            return TryFiniteDouble(n2, out double d2) ? d2 : throw new InvalidDataException("Invalid number: " + key);
        return null;
    }

    public static double? Stock(JsonObject economy, string which) => Reading(economy, which + "Stock");

    public static double? Population(IEnumerable<JsonObject> cities)
    {
        decimal total = 0m;
        foreach (var c in cities)
        {
            var lm = c["LiveMeasures"] as JsonObject;
            double? val = Reading(lm?["ExactYields"] as JsonObject, "Population") ?? Reading(c, "Population");
            if (!val.HasValue || val.Value < 0) return null;
            total += ToDec(val.Value);
        }
        return (double)total;
    }

    public static bool IsDraft(JsonObject p)
    {
        string status = p["Status"]?.GetValue<string>() ?? "";
        string slot = p["EditorSlot"]?.GetValue<string>() ?? "";
        return status == "Draft" || (status == "None" && (slot == "CurrentSurrenderToOtherProposition" || slot == "ForcedOtherToSurrenderProposition"));
    }

    public static int? IncomingSurrenders(JsonArray rows, int seat)
    {
        int count = 0;
        foreach (var n in rows)
        {
            if (n is not JsonObject row) return null;
            string status = row["Status"]?.GetValue<string>() ?? "";
            if (status != "Proposed" && status != "Countered") continue;
            int? winner = OptStrictInt(row, "WinnerEmpireIndex"), loser = OptStrictInt(row, "LoserEmpireIndex");
            if (seat != winner && seat != loser) continue;
            if ((row.TryGetPropertyValue("EditorSlot", out var es) && es != null) || !TryStrictBool(row["IsForced"], out bool isForced)) return null;
            if ((isForced ? loser : winner) == seat) count++;
        }
        return count;
    }

    public static Dictionary<string, double?> Measures(JsonObject v)
    {
        var e = v["Economy"]!.AsObject();
        var m = v["Military"]!.AsObject();
        var d = v["Diplomacy"]!.AsObject();
        var meta = v["Meta"]!.AsObject();
        var a = v["EraAndCulture"]!.AsObject();
        var tech = v["Technology"]!.AsObject();
        int seats = ReqStrictInt(meta, "NumberOfMajorEmpires");
        int own = ReqStrictInt(meta, "EmpireIndex");
        var counts = e["CityCounts"] as JsonObject ?? new JsonObject();
        var cities = v["Settlements"]!.AsArray().OfType<JsonObject>()
            .Where(c => c["Status"]?.GetValue<string>() == "City" && !(c["CityFlags"]?.GetValue<string>() ?? "").Contains("Captured", StringComparison.Ordinal))
            .ToList();
        int activeBattles = m["ActiveBattles"]!.AsArray().OfType<JsonObject>()
            .Count(b => b["IsFinished"] is JsonValue fv && fv.GetValueKind() == JsonValueKind.False &&
                OptStrictInt(b["ViewerTurn"] as JsonObject, "EmpireIndex") == own);
        var majorRels = d["MajorRelations"]!.AsArray().OfType<JsonObject>().ToList();
        var atWar = majorRels.Where(r => r.TryGetPropertyValue("IsAtWar", out var wn) && wn is JsonValue wv && wv.GetValueKind() == JsonValueKind.True).ToList();
        bool warKnown = majorRels.All(r => r.TryGetPropertyValue("IsAtWar", out var wn) && TryStrictBool(wn, out _)) &&
            atWar.All(r => r["WarScoreStatus"]?.GetValue<string>() is "Direct" or "Linked");
        Require(atWar.All(r => { int idx = ReqStrictInt(r, "OtherEmpireIndex"); return idx >= 0 && idx < seats && idx != own; }), "invalid war participant");
        var avail = cities.SelectMany(c => (c["AvailableConstructions"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            .Where(q => q["Category"]?.GetValue<string>() == "Unit").ToList();
        var entries = cities.SelectMany(c => (c["StabilityBreakdown"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            .Where(x =>
            {
                string? desc = x["DescriptorName"] is JsonValue dv && dv.TryGetValue<string>(out var ds) ? ds : null;
                string? fallback = x["Label"] is JsonValue lv && lv.TryGetValue<string>(out var ls) ? ls : null;
                return (!string.IsNullOrEmpty(desc) ? desc : fallback) == BankruptEffect;
            })
            .Select(x => Reading(x, "Gain")).ToList();
        double? stability = entries.Count > 0 && entries.All(x => x.HasValue) ? (double)entries.Sum(x => ToDec(x!.Value)) : null;
        var surrenders = d["SurrenderPropositions"]!.AsArray();
        var ownArmies = m["OwnArmies"]!.AsArray().OfType<JsonObject>().ToList();
        var ownSq = m["OwnSquadrons"]!.AsArray().OfType<JsonObject>().ToList();

        var result = new Dictionary<string, double?>(StringComparer.Ordinal)
        {
            ["Alive"] = ReqBool(meta, "IsAlive") ? 1 : 0,
            ["Era"] = ReqStrictInt(a, "CurrentEraIndex"),
            ["Stars"] = ReqStrictInt(a, "EraStarsEarned"),
            ["Fame"] = Reading(meta, "OwnFame"),
            ["Money"] = Stock(e, "Money"),
            ["MoneyNet"] = Reading(e, "MoneyNet"),
            ["DeficitEndings"] = OptFinite(e, "ConsecutiveTurnsInMoneyDeficit"),
            ["DebtStability"] = stability,
            ["Influence"] = Stock(e, "Influence"),
            ["ResearchNet"] = Reading(e, "ResearchNet"),
            ["Technologies"] = ReqStrictInt(tech, "CompletedCount"),
            ["ControlledCities"] = cities.Count,
            ["Occupied"] = OptFinite(counts, "OccupiedCityCount"),
            ["Captured"] = OptFinite(counts, "CapturedCityCount"),
            ["CityCapUsed"] = OptFinite(e, "CityCountingTowardCap"),
            ["ControlledPopulation"] = Population(cities),
            ["AvailableUnitEntries"] = avail.Count > 0 ? avail.Count(x => ReqBool(x, "IsAvailable")) : null,
            ["Queued"] = cities.Sum(c => c["ConstructionQueue"]!.AsArray().Count),
            ["Armies"] = ownArmies.Count,
            ["ArmyUnits"] = ownArmies.Sum(ar => ar["Units"]!.AsArray().Count),
            ["Squadrons"] = ownSq.Count,
            ["Aircraft"] = ownSq.Sum(sq => ReqStrictInt(sq, "UnitCount")),
            ["DirectWars"] = warKnown ? atWar.Count(r => r["WarScoreStatus"]?.GetValue<string>() == "Direct") : null,
            ["LinkedConflicts"] = warKnown ? atWar.Count(r => r["WarScoreStatus"]?.GetValue<string>() == "Linked") : null,
            ["ActiveBattles"] = activeBattles,
            ["SurrenderDrafts"] = surrenders.OfType<JsonObject>().Count(p => IsDraft(p) && OptStrictInt(p, "EmpireToFill") == own),
            ["IncomingTerms"] = IncomingSurrenders(surrenders, own)
        };
        Require(result.Values.All(x => !x.HasValue || double.IsFinite(x.Value)), "invalid outcome metric");
        return result;
    }

    public static void VerifyNotes(JsonObject n, JsonObject refObj, int count, bool isResult)
    {
        int expected = ReqStrictInt(refObj, isResult ? "StopTurn" : "Turn");
        int fpv = ReqStrictInt(refObj, "FingerprintVersion");
        Require(ReqStrictInt(n, "Schema") == 1 && n["Mode"]?.GetValue<string>() == (isResult ? "PlayerResult" : "PlayerOpening") &&
            ReqStrictInt(n, "FingerprintVersion") == fpv && ReadableFingerprint(fpv) &&
            n["PreparationId"]?.GetValue<string>() == refObj["Id"]?.GetValue<string>() &&
            ReqStrictInt(n, "StartTurn") == ReqStrictInt(refObj, "Turn") &&
            ReqStrictInt(n, "StopTurn") == ReqStrictInt(refObj, "StopTurn") &&
            n["GameId"]?.GetValue<string>() == refObj["GameId"]?.GetValue<string>() &&
            n["LoadId"]?.GetValue<string>() == refObj["LoadId"]?.GetValue<string>() &&
            ReqStrictInt(n, "Turn") == expected && ReqStrictInt(n, "NumberOfMajorEmpires") == count &&
            ReqBool(n, "AllSeatsHeld") && n["CurrentSandboxState"]?.GetValue<string>() == "SandboxState_TurnMain" &&
            n["OpeningDigest"]?.GetValue<string>() == refObj["Fingerprint"]?.GetValue<string>() &&
            Hex64.IsMatch(n["ObservedDigest"]?.GetValue<string>() ?? ""), "mismatched result binding");
        int noteFrame = ReqStrictInt(n, "SandboxFrame"), refFrame = ReqStrictInt(refObj, "SandboxFrame");
        if (isResult) Require(noteFrame > refFrame, "final frame predates player decisions");
        else Require(noteFrame == refFrame && n["ObservedDigest"]?.GetValue<string>() == refObj["Fingerprint"]?.GetValue<string>(), "different player opening");
    }

    public static Dictionary<int, Dictionary<string, double?>> Group(string root, int turn, JsonObject note, int frame, int count)
    {
        string folder = Path.Combine(root, "turns", $"turn_{turn:D4}");
        Require(count >= 2 && count <= 10 && Directory.Exists(folder), "missing or invalid player group");
        var files = Directory.EnumerateDirectories(folder, "empire_*")
            .Select(d => Path.Combine(d, "human_view.json.gz")).Where(File.Exists)
            .OrderBy(p => p, StringComparer.Ordinal).ToList();
        Require(files.Count == count, "missing or duplicate player rows");
        var result = new Dictionary<int, Dictionary<string, double?>>();
        foreach (string p in files)
        {
            ScenarioJson.NoSymlink(p);
            using var fs = File.OpenRead(p);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            var v = JsonNode.Parse(gz)!.AsObject();
            var meta = v["Meta"]!.AsObject();
            int seat = ReqStrictInt(meta, "EmpireIndex");
            string parentName = Path.GetFileName(Path.GetDirectoryName(p)!);
            bool unavailEmpty = v.TryGetPropertyValue("UnavailableSections", out var uv) && uv is JsonArray ua && ua.Count == 0;
            bool noGod = !(v["Map"]!["ExploredHexTiles"] as JsonArray ?? new JsonArray())
                .OfType<JsonObject>().Any(h => h.TryGetPropertyValue("VisibilityState", out var vsNode) && vsNode != null &&
                    (!ScenarioJson.IsStr(vsNode, out string vs) || vs == "GodOmniscient"));
            bool noGodRes = !((v["Economy"] as JsonObject)?["Resources"] as JsonArray ?? new JsonArray())
                .OfType<JsonObject>().Any(r => r.TryGetPropertyValue("HaveGodAccess", out var gn) && IsNodeTruthy(gn));
            Require(seat >= 0 && seat < count && !result.ContainsKey(seat) && parentName == $"empire_{seat}" &&
                meta["GameId"]?.GetValue<string>() == note["GameId"]?.GetValue<string>() &&
                meta["LoadId"]?.GetValue<string>() == note["LoadId"]?.GetValue<string>() &&
                ReqStrictInt(meta, "SandboxFrame") == frame && ReqStrictInt(meta, "Turn") == turn &&
                ReqStrictInt(meta, "NumberOfMajorEmpires") == count && SeedHidden(meta) &&
                ReqBool(v["Map"]!.AsObject(), "HexTilesIncluded") && unavailEmpty && noGod && noGodRes,
                "mixed, incomplete or observer frame");
            BankPort.Facts(v);
            result[seat] = Measures(v);
        }
        return result;
    }

    public static JsonObject Contrast(JsonObject first, JsonObject? second = null, JsonObject? design = null)
    {
        var expected = new SortedSet<string>(StringComparer.Ordinal);
        if (second != null)
        {
            Require(ReqStrictInt(first, "Version") == ReqStrictInt(second, "Version") &&
                first["Game"]?.GetValue<string>() == second["Game"]?.GetValue<string>() &&
                first["Load"]?.GetValue<string>() != second["Load"]?.GetValue<string>() &&
                first["ID"]?.GetValue<string>() != second["ID"]?.GetValue<string>() &&
                ReqStrictInt(first, "Start") == ReqStrictInt(second, "Start") &&
                ReqStrictInt(first, "End") == ReqStrictInt(second, "End") &&
                first["Before"]!.AsObject().Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal)
                    .SequenceEqual(second["Before"]!.AsObject().Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal)),
                "mismatched time span, duplicate session or game");
            if (design != null)
            {
                Require(first["Source"]?.GetValue<string>() == "Player" && second["Source"]?.GetValue<string>() == "Player" &&
                    design["Scope"]?.GetValue<string>() == "operator" && ReqBool(design, "WithinDesign") && ReqBool(design, "SameSource") &&
                    ReqStrictInt(design, "FingerprintVersion") == ReqStrictInt(first, "Version") &&
                    ReqStrictInt(design, "Turn") == ReqStrictInt(first, "Start") &&
                    design["First"]?.GetValue<string>() == first["Fingerprint"]?.GetValue<string>() &&
                    design["Second"]?.GetValue<string>() == second["Fingerprint"]?.GetValue<string>() &&
                    SameIntList(first["Seats"]!.AsArray(), second["Seats"]!.AsArray()) &&
                    ReqBool(first, "Manual") == ReqBool(second, "Manual"), "trial mismatch against pair.json");
                if (design["Players"] is JsonObject settings)
                    Require(SameIntList(settings["Seats"]!.AsArray(), first["Seats"]!.AsArray()) &&
                        ReqStrictInt(settings, "Turns") == ReqStrictInt(first, "End") - ReqStrictInt(first, "Start") &&
                        ReqBool(settings, "ManualBattles") == ReqBool(first, "Manual"), "different planned player assignment or duration");
                foreach (var n in design["ExpectedChanges"]!.AsArray()) expected.Add(n!.GetValue<string>());
                var changePaths = design["Changes"]!.AsArray().OfType<JsonObject>().Select(c => c["Path"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
                Require(expected.SetEquals(changePaths) && (design["UnexpectedChanges"]!.AsArray().Count == 0) &&
                    (design["MissingChanges"]!.AsArray().Count == 0), "invalid design records");
            }
            else Require(first["Fingerprint"]?.GetValue<string>() == second["Fingerprint"]?.GetValue<string>(),
                "unequal openings require an explicit checked pair");
        }
        else Require(design == null, "a pair requires two player results");

        var rows = new JsonArray();
        var beforeA = first["Before"]!.AsObject();
        var afterA = first["After"]!.AsObject();
        foreach (var seatKey in beforeA.Select(kv => kv.Key).OrderBy(int.Parse))
        {
            var bm = beforeA[seatKey]!.AsObject();
            var am = afterA[seatKey]!.AsObject();
            foreach (var kv in bm)
            {
                double? a = OptFinite(bm, kv.Key), x = OptFinite(am, kv.Key);
                decimal? aChg = SignedDiff(x, a);
                var row = new JsonObject
                {
                    ["Seat"] = int.Parse(seatKey), ["Metric"] = kv.Key,
                    ["AStart"] = ToJsonNum(a), ["AEnd"] = ToJsonNum(x), ["AChange"] = ToJsonNum(aChg)
                };
                if (second != null)
                {
                    var bm2 = second["Before"]![seatKey]!.AsObject();
                    var am2 = second["After"]![seatKey]!.AsObject();
                    double? b = OptFinite(bm2, kv.Key), y = OptFinite(am2, kv.Key);
                    if (expected.Count == 0) Require(a == b, "an observed starting measure differs despite equal opening digests");
                    decimal? bChg = SignedDiff(y, b);
                    row["BStart"] = ToJsonNum(b); row["BEnd"] = ToJsonNum(y); row["BChange"] = ToJsonNum(bChg);
                    row["EndDifference"] = ToJsonNum(SignedDiff(y, x));
                    row["ChangeDifference"] = (aChg.HasValue && bChg.HasValue) ? ToJsonNum(bChg.Value - aChg.Value) : null;
                }
                rows.Add(row);
            }
        }
        var arms = new JsonArray();
        foreach (var src in second == null ? new[] { first } : new[] { first, second })
        {
            var copy = new JsonObject();
            foreach (var kv in src)
                if (kv.Key is not ("Before" or "After" or "ID" or "Game" or "Load"))
                    copy[kv.Key] = kv.Value?.DeepClone();
            arms.Add(copy);
        }
        return new JsonObject
        {
            ["Schema"] = 1, ["Scope"] = "operator", ["Arms"] = arms,
            ["ExpectedOpeningDifferences"] = new JsonArray(expected.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray()),
            ["Rows"] = rows
        };
    }

    public static void WriteJsonNew(string path, JsonObject doc)
    {
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(fs, new UTF8Encoding(false));
        writer.Write(doc.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    public static void WriteCsvNew(string path, JsonArray rows)
    {
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(fs, new UTF8Encoding(true));
        if (rows.Count == 0) return;
        var cols = rows[0]!.AsObject().Select(kv => kv.Key).ToList();
        writer.WriteLine(string.Join(",", cols.Select(EscapeCsv)));
        foreach (var r in rows.OfType<JsonObject>())
            writer.WriteLine(string.Join(",", cols.Select(c => EscapeCsv(r[c]?.ToJsonString() ?? ""))));
    }

    public static int RunSelfTest(string repoRoot)
    {
        string props = Path.Combine(Path.GetFullPath(repoRoot), "Directory.Build.props");
        string? rel = XDocument.Load(props).Root?.Element("PropertyGroup")?.Element("ArenaReleaseVersion")?.Value;
        Require(!string.IsNullOrEmpty(rel) && SemVer.IsMatch(rel), "ArenaReleaseVersion unavailable");

        // 1. Decimal SignedDiff precision (0.3 - 0.1 == 0.2 exact)
        Require(SignedDiff(0.3, 0.1) == 0.2m && SignedDiff(null, 1.0) == null && SignedDiff(1.0, null) == null, "SignedDiff failed");

        // 2. Measures: excludes Captured cities, computes Bankrupt descriptor, hides unknown war counts
        var view = BuildSampleView(0, 100.5, 10, true);
        var meas = Measures(view);
        Require(meas["ControlledCities"] == 1 && meas["DebtStability"] == -5 && meas["DirectWars"] == 1 &&
            meas["LinkedConflicts"] == 0 && meas["ActiveBattles"] == 1 && meas["IncomingTerms"] == 1 && meas["SurrenderDrafts"] == 1,
            "Measures baseline mismatch");
        view["Diplomacy"]!["MajorRelations"]![0]!["WarScoreStatus"] = "Unknown";
        Require(Measures(view)["DirectWars"] == null && Measures(view)["LinkedConflicts"] == null, "Unknown war status leaked");

        // 3. SeedHidden checks pre- and post-0.6.17 rules
        Require(SeedHidden(new JsonObject { ["WorldSeed"] = null, ["BridgeVersion"] = "0.6.20" }), "null seed post-0.6.17");
        Require(!SeedHidden(new JsonObject { ["WorldSeed"] = 0, ["BridgeVersion"] = "0.6.20" }), "0 seed post-0.6.17");
        Require(SeedHidden(new JsonObject { ["WorldSeed"] = 0, ["BridgeVersion"] = "0.6.16" }), "0 seed legacy");
        Require(!SeedHidden(new JsonObject { ["BridgeVersion"] = "0.6.20" }), "missing WorldSeed");

        // 4. VerifyNotes opening vs result binding
        string fp = new string('A', 64);
        var refObj = new JsonObject { ["Turn"] = 10, ["StopTurn"] = 12, ["SandboxFrame"] = 50, ["FingerprintVersion"] = 14, ["Id"] = "id1", ["GameId"] = "g", ["LoadId"] = "l1", ["Fingerprint"] = fp };
        var noteOpen = new JsonObject { ["Schema"] = 1, ["Mode"] = "PlayerOpening", ["FingerprintVersion"] = 14, ["PreparationId"] = "id1", ["StartTurn"] = 10, ["StopTurn"] = 12, ["GameId"] = "g", ["LoadId"] = "l1", ["Turn"] = 10, ["NumberOfMajorEmpires"] = 2, ["AllSeatsHeld"] = true, ["CurrentSandboxState"] = "SandboxState_TurnMain", ["OpeningDigest"] = fp, ["ObservedDigest"] = fp, ["SandboxFrame"] = 50 };
        VerifyNotes(noteOpen, refObj, 2, false);
        var noteRes = noteOpen.DeepClone().AsObject(); noteRes["Mode"] = "PlayerResult"; noteRes["Turn"] = 12; noteRes["SandboxFrame"] = 60;
        VerifyNotes(noteRes, refObj, 2, true);
        ExpectFail(() => { var bad = noteRes.DeepClone().AsObject(); bad["SandboxFrame"] = 50; VerifyNotes(bad, refObj, 2, true); }, "result frame not advanced");

        // 5. Contrast single/pair/mismatch rejection
        var armA = BuildArm("l1", "id1", fp, 100, 120);
        var armB = BuildArm("l2", "id2", fp, 100, 130);
        var single = Contrast(armA);
        Require(single["Arms"]!.AsArray().Count == 1 && !single["Arms"]![0]!.AsObject().ContainsKey("ID"), "single arm redaction");
        var pair = Contrast(armA, armB);
        Require(TryExactDec(pair["Rows"]![0]!["EndDifference"], out decimal endDiff) && endDiff == 10m &&
                TryExactDec(pair["Rows"]![0]!["ChangeDifference"], out decimal chgDiff) && chgDiff == 10m, "pair diff");
        ExpectFail(() => Contrast(armA, BuildArm("l2", "id2", new string('B', 64), 100, 130)), "unequal digest without design");
        ExpectFail(() => Contrast(armA, BuildArm("l2", "id2", fp, 99, 130)), "start metric drift with equal digest");
        ExpectFail(() => Contrast(armA, null, new JsonObject()), "design without pair");

        Console.WriteLine("OutcomesPort self-test passed (5/5 suites).");
        return 0;
    }

    private static JsonObject BuildArm(string load, string id, string fp, double beforeMoney, double afterMoney) => new()
    {
        ["Version"] = 14, ["Source"] = "Player", ["OpeningHeld"] = true, ["Start"] = 10, ["End"] = 12,
        ["Game"] = "g", ["Load"] = load, ["ID"] = id, ["Fingerprint"] = fp, ["Seats"] = new JsonArray(0), ["Manual"] = true,
        ["Flags"] = new JsonObject { ["Failures"] = 0, ["Pending"] = 0, ["DegradedGate"] = 0, ["ProviderErrors"] = 0 },
        ["Before"] = new JsonObject { ["0"] = new JsonObject { ["Money"] = beforeMoney } },
        ["After"] = new JsonObject { ["0"] = new JsonObject { ["Money"] = afterMoney } }
    };

    private static JsonObject BuildSampleView(int seat, double money, int pop, bool atWar) => new()
    {
        ["Meta"] = new JsonObject { ["EmpireIndex"] = seat, ["NumberOfMajorEmpires"] = 2, ["IsAlive"] = true, ["OwnFame"] = 42 },
        ["EraAndCulture"] = new JsonObject { ["CurrentEraIndex"] = 2, ["EraStarsEarned"] = 7 },
        ["Technology"] = new JsonObject { ["CompletedCount"] = 5 },
        ["Economy"] = new JsonObject { ["MoneyStock"] = money, ["MoneyNet"] = 3.5, ["InfluenceStock"] = 20, ["ResearchNet"] = 8, ["CityCountingTowardCap"] = 1, ["CityCounts"] = new JsonObject { ["OccupiedCityCount"] = 0, ["CapturedCityCount"] = 1 } },
        ["Settlements"] = new JsonArray(
            new JsonObject { ["Status"] = "City", ["CityFlags"] = "", ["Population"] = pop, ["ConstructionQueue"] = new JsonArray(new JsonObject()), ["AvailableConstructions"] = new JsonArray(new JsonObject { ["Category"] = "Unit", ["IsAvailable"] = true }), ["StabilityBreakdown"] = new JsonArray(new JsonObject { ["DescriptorName"] = BankruptEffect, ["Gain"] = -5 }) },
            new JsonObject { ["Status"] = "City", ["CityFlags"] = "Captured", ["Population"] = 9, ["ConstructionQueue"] = new JsonArray(), ["AvailableConstructions"] = new JsonArray() }),
        ["Military"] = new JsonObject { ["ActiveBattles"] = new JsonArray(new JsonObject { ["IsFinished"] = false, ["ViewerTurn"] = new JsonObject { ["EmpireIndex"] = seat } }), ["OwnArmies"] = new JsonArray(), ["OwnSquadrons"] = new JsonArray() },
        ["Diplomacy"] = new JsonObject
        {
            ["MajorRelations"] = new JsonArray(new JsonObject { ["OtherEmpireIndex"] = 1, ["IsAtWar"] = atWar, ["WarScoreStatus"] = "Direct" }),
            ["SurrenderPropositions"] = new JsonArray(
                new JsonObject { ["WinnerEmpireIndex"] = seat, ["LoserEmpireIndex"] = 1, ["EmpireToFill"] = seat, ["Status"] = "Draft", ["EditorSlot"] = "ForcedOtherToSurrenderProposition" },
                new JsonObject { ["WinnerEmpireIndex"] = seat, ["LoserEmpireIndex"] = 1, ["Status"] = "Proposed", ["EditorSlot"] = null, ["IsForced"] = false })
        }
    };

    private static bool IsNodeTruthy(JsonNode? n)
    {
        if (n == null) return false;
        if (TryStrictBool(n, out bool b)) return b;
        if (n is JsonValue jv && jv.TryGetValue<string>(out var s)) return s.Length > 0;
        if (TryFiniteDouble(n, out double d)) return d != 0.0;
        if (n is JsonArray arr) return arr.Count > 0;
        if (n is JsonObject obj) return obj.Count > 0;
        return true;
    }
    private static bool TryExactDec(JsonNode? n, out decimal d)
    {
        if (n is JsonValue jv && jv.GetValueKind() == JsonValueKind.Number &&
            decimal.TryParse(jv.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d))
            return true;
        d = 0m;
        return false;
    }
    private static decimal ToDec(double d) => decimal.TryParse(d.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var m) ? m : throw new InvalidDataException("Numeric overflow in outcome calculation");
    private static JsonNode? ToJsonNum(double? v) => v.HasValue ? JsonValue.Create(v.Value) : null;
    private static JsonNode? ToJsonNum(decimal? v) => v.HasValue ? JsonValue.Create(v.Value) : null;
    private static bool IsStrictInt(JsonNode? n, out int v) { if (ScenarioJson.IsExactInt(n, out long lv) && lv >= int.MinValue && lv <= int.MaxValue) { v = (int)lv; return true; } v = 0; return false; }
    private static int ReqStrictInt(JsonObject o, string k) => o.TryGetPropertyValue(k, out var n) && IsStrictInt(n, out int v) ? v : throw new InvalidDataException("Expected int: " + k);
    private static int? OptStrictInt(JsonObject? o, string k) => o != null && o.TryGetPropertyValue(k, out var n) && IsStrictInt(n, out int v) ? v : null;
    private static bool TryStrictBool(JsonNode? n, out bool b) { if (n is JsonValue jv && jv.GetValueKind() is JsonValueKind.True or JsonValueKind.False) { b = jv.GetValue<bool>(); return true; } b = false; return false; }
    private static bool ReqBool(JsonObject o, string k) => o.TryGetPropertyValue(k, out var n) && TryStrictBool(n, out bool b) ? b : throw new InvalidDataException("Expected bool: " + k);
    private static bool TryFiniteDouble(JsonNode? n, out double d) => ScenarioJson.IsNumber(n, out d);
    private static double? OptFinite(JsonObject o, string k) => o.TryGetPropertyValue(k, out var n) && n != null ? (TryFiniteDouble(n, out double d) ? d : throw new InvalidDataException("Invalid number: " + k)) : null;
    private static bool SameIntList(JsonArray a, JsonArray b) => a.Count == b.Count && a.Select(x => IsStrictInt(x, out int v) ? v : throw new InvalidDataException("Expected int")).SequenceEqual(b.Select(x => IsStrictInt(x, out int v) ? v : throw new InvalidDataException("Expected int")));
    private static string EscapeCsv(string s) => (s.Contains(',') || s.Contains('"') || s.Contains('\n') || s.Contains('\r')) ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    private static void Require(bool ok, string msg) { if (!ok) throw new InvalidDataException(msg); }
    private static void ExpectFail(Action act, string why) { bool bad = false; try { act(); } catch (InvalidDataException) { bad = true; } if (!bad) throw new InvalidOperationException("Expected rejection: " + why); }
}
