using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.ScenarioBank;

public static class MapDifferencePort
{
    public const int CurrentFingerprintVersion = 14;

    public static readonly string[] Columns =
    {
        "TileIndex", "VisibilityState", "TerritoryIndex", "DistrictName", "ResourceDepositName",
        "VisibleArmyGuid", "VisibleSquadronGuid"
    };

    public sealed class MapCellChange
    {
        public int Seat { get; set; }
        public int TileIndex { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public string Field { get; set; } = string.Empty;
        public JsonNode? Before { get; set; }
        public JsonNode? After { get; set; }
    }

    private static readonly Regex VerRx = new(@"^[0-9]+\.[0-9]+\.[0-9]+\z", RegexOptions.CultureInvariant);

    public static bool ReadableFingerprint(int? version, int minimum = 4) =>
        version is int v && v >= minimum && v <= CurrentFingerprintVersion;

    public static bool SeedHidden(JsonObject meta)
    {
        if (!meta.ContainsKey("WorldSeed")) return false;
        var seed = meta["WorldSeed"];
        if (seed == null) return true;
        if (meta.ContainsKey("BridgeVersion") && meta["BridgeVersion"] != null)
        {
            if (!ScenarioJson.IsStr(meta["BridgeVersion"], out string vs) || !VerRx.IsMatch(vs)) return false;
            string[] parts = vs.Split('.');
            if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int maj) ||
                !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int min) ||
                !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int pat))
                return false;
            if (maj > 0 || (maj == 0 && (min > 6 || (min == 6 && pat >= 17)))) return false;
        }
        return ScenarioJson.IsExactInt(seed, out long si) && si == 0L;
    }

    private static bool IsTruthyNode(JsonNode? node)
    {
        if (node == null) return false;
        if (ScenarioJson.IsBool(node, out bool b)) return b;
        if (ScenarioJson.IsNumber(node, out double d)) return d != 0d;
        if (ScenarioJson.IsStr(node, out string s)) return s.Length > 0;
        if (node is JsonArray arr) return arr.Count > 0;
        if (node is JsonObject obj) return obj.Count > 0;
        return true;
    }

    internal static string EnsureAsciiJson(JsonNode? node)
    {
        if (node == null) return "null";
        if (node is JsonObject obj)
            return "{" + string.Join(",", obj.Select(kv => EnsureAsciiString(kv.Key) + ":" + EnsureAsciiJson(kv.Value))) + "}";
        if (node is JsonArray arr)
            return "[" + string.Join(",", arr.Select(EnsureAsciiJson)) + "]";
        if (node is JsonValue jv)
        {
            if (ScenarioJson.IsBool(jv, out bool b)) return b ? "true" : "false";
            if (ScenarioJson.IsStr(jv, out string s)) return EnsureAsciiString(s);
            if (ScenarioJson.IsExactInt(jv, out long lv)) return lv.ToString(CultureInfo.InvariantCulture);
            if (jv.TryGetValue<ulong>(out ulong ulv)) return ulv.ToString(CultureInfo.InvariantCulture);
            if (ScenarioJson.IsNumber(jv, out double dv))
            {
                string fs = dv.ToString("R", CultureInfo.InvariantCulture);
                return fs.IndexOfAny(new[] { '.', 'e', 'E' }) < 0 ? fs + ".0" : fs;
            }
        }
        return node.ToJsonString();
    }

    private static string EnsureAsciiString(string value)
    {
        var sb = new StringBuilder(value.Length + 2);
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
                    if (c < 0x20 || c >= 0x80)
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }

    private static bool NodesEqual(JsonNode? a, JsonNode? b) => ComparePort.AreJsonEqual(a, b);

    public static string Scope(string archivePath, JsonObject report)
    {
        string dir = File.Exists(archivePath) ? Path.GetDirectoryName(archivePath)! : archivePath;
        if (Directory.Exists(Path.Combine(dir, "turns")))
        {
            if (!ScenarioJson.IsExactInt(report["Turn"], out long turnNum))
                throw new InvalidDataException("map details require the exact archive for a supported opening version");
            dir = Path.Combine(dir, "turns", $"turn_{turnNum:D4}");
        }
        string opPath = Path.Combine(dir, "operator.json");
        string text = File.ReadAllText(opPath, Encoding.UTF8);
        if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
        var linked = JsonNode.Parse(text) as JsonObject;
        int? fpv = ScenarioJson.IsExactInt(report["FingerprintVersion"], out long fpvLong) && fpvLong >= int.MinValue && fpvLong <= int.MaxValue
            ? (int?)fpvLong
            : null;
        if (linked == null || ComparePort.Differences(linked, report, "R").Any() || !ReadableFingerprint(fpv, 3))
            throw new InvalidDataException("map details require the exact archive for a supported opening version");
        return dir;
    }

    private static (int Width, int Height, SortedDictionary<int, JsonObject> Cells) ReadCells(string archiveDir, JsonObject report, int index)
    {
        string gzPath = Path.Combine(archiveDir, $"empire_{index}", "human_view.json.gz");
        JsonObject v;
        using (var fs = File.OpenRead(gzPath))
        using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            v = JsonNode.Parse(gz) as JsonObject ?? throw new InvalidDataException("invalid human view json");

        var meta = v["Meta"] as JsonObject ?? throw new InvalidDataException("archive and opening have different player scopes");
        var map = v["Map"] as JsonObject ?? throw new InvalidDataException("archive and opening have different player scopes");
        bool hasGod = false;
        if (v["Economy"]?["Resources"] is JsonArray resArr)
            hasGod = resArr.Any(r => IsTruthyNode(r?["HaveGodAccess"]));
        int seatsCount = report["Seats"]!.AsArray().Count;
        if (!ScenarioJson.IsBool(map["HexTilesIncluded"], out bool hexInc) || !hexInc ||
            !ScenarioJson.IsExactInt(meta["EmpireIndex"], out long empIdx) || empIdx != index ||
            !SeedHidden(meta) ||
            !ScenarioJson.IsExactInt(meta["SandboxFrame"], out long frame) ||
            !ScenarioJson.IsExactInt(report["EndFrame"], out long endFrame) || frame != endFrame ||
            ScenarioJson.GetStrOrNull(meta, "LoadId") != ScenarioJson.GetStrOrNull(report, "LoadId") ||
            ScenarioJson.GetStrOrNull(meta, "GameId") != ScenarioJson.GetStrOrNull(report, "GameId") ||
            !ScenarioJson.IsExactInt(meta["Turn"], out long turn) ||
            !ScenarioJson.IsExactInt(report["Turn"], out long repTurn) || turn != repTurn ||
            !ScenarioJson.IsExactInt(meta["NumberOfMajorEmpires"], out long maj) || maj != seatsCount ||
            hasGod)
            throw new InvalidDataException("archive and opening have different player scopes");

        if (!ScenarioJson.IsExactInt(meta["WorldWidth"], out long widthLong) ||
            !ScenarioJson.IsExactInt(meta["WorldHeight"], out long heightLong) ||
            widthLong <= 0 || heightLong <= 0 || widthLong > int.MaxValue || heightLong > int.MaxValue)
            throw new InvalidDataException("ambiguous or non-player map row");
        int width = (int)widthLong;
        int height = (int)heightLong;
        var cells = new SortedDictionary<int, JsonObject>();
        var rawTiles = map["ExploredHexTiles"] as JsonArray ?? throw new InvalidDataException("ambiguous or non-player map row");
        var tiles = rawTiles
            .Select(n => n as JsonObject ?? throw new InvalidDataException("ambiguous or non-player map row"))
            .OrderBy(h => ScenarioJson.IsExactInt(h["TileIndex"], out long ti) ? ti : throw new InvalidDataException("ambiguous or non-player map row"));
        foreach (var row in tiles)
        {
            if (!ScenarioJson.IsExactInt(row["TileIndex"], out long kLong) ||
                kLong < 0 || kLong >= widthLong * heightLong ||
                !ScenarioJson.IsExactInt(row["Column"], out long col) || col != kLong % widthLong ||
                !ScenarioJson.IsExactInt(row["Row"], out long rowNum) || rowNum != kLong / widthLong)
                throw new InvalidDataException("ambiguous or non-player map row");
            int k = (int)kLong;
            string? vis = ScenarioJson.GetStrOrNull(row, "VisibilityState");
            bool hasArmy = IsTruthyNode(ScenarioJson.Prop(row, "VisibleArmyGuid"));
            bool hasSq = IsTruthyNode(ScenarioJson.Prop(row, "VisibleSquadronGuid"));
            if (cells.ContainsKey(k) ||
                (vis != "LiveVisible" && vis != "ExploredFogged") ||
                (vis != "LiveVisible" && (hasArmy || hasSq)))
                throw new InvalidDataException("ambiguous or non-player map row");
            var obj = new JsonObject();
            foreach (string colName in Columns)
            {
                if (!row.ContainsKey(colName))
                    throw new InvalidDataException("ambiguous or non-player map row");
                obj[colName] = row[colName]?.DeepClone();
            }
            cells[k] = obj;
        }
        var arr = new JsonArray();
        foreach (var c in cells.Values) arr.Add(c.DeepClone());
        string compact = EnsureAsciiJson(arr);
        string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(compact)));
        string expected = (ScenarioJson.GetStrOrNull(report["Seats"]![index] as JsonObject, "MapDigest")
            ?? throw new InvalidDataException($"map contents do not match the archived report for E{index}")).ToUpperInvariant();
        if (digest != expected)
            throw new InvalidDataException($"map contents do not match the archived report for E{index}");
        return (width, height, cells);
    }

    public static List<MapCellChange> CellChanges(JsonObject a, JsonObject b, string left, string right)
    {
        if (!ScenarioJson.IsExactInt(a["FingerprintVersion"], out long fpvA) ||
            !ScenarioJson.IsExactInt(b["FingerprintVersion"], out long fpvB) ||
            fpvA != fpvB)
            throw new InvalidDataException("maps require matching opening versions");
        if (!ScenarioJson.IsExactInt(a["Turn"], out long turnA) ||
            !ScenarioJson.IsExactInt(b["Turn"], out long turnB) ||
            turnA != turnB || turnA < int.MinValue || turnA > int.MaxValue ||
            a["Seats"] is not JsonArray sa || b["Seats"] is not JsonArray sb || sa.Count != sb.Count)
            throw new InvalidDataException("maps require a matching turn and seat count");
        int seatCount = sa.Count;
        string leftDir = Scope(left, a);
        string rightDir = Scope(right, b);
        var results = new List<MapCellChange>();
        for (int seat = 0; seat < seatCount; seat++)
        {
            var (w, h, first) = ReadCells(leftDir, a, seat);
            var (width, height, second) = ReadCells(rightDir, b, seat);
            if (w != width || h != height) throw new InvalidDataException("map sizes differ");
            var allKeys = first.Keys.Union(second.Keys).OrderBy(k => k);
            foreach (int k in allKeys)
            {
                bool inA = first.TryGetValue(k, out var oldCell);
                bool inB = second.TryGetValue(k, out var newCell);
                if (!inA || !inB)
                {
                    results.Add(new MapCellChange { Seat = seat, TileIndex = k, X = k % w, Y = k / w, Field = "Explored", Before = JsonValue.Create(inA), After = JsonValue.Create(inB) });
                    continue;
                }
                for (int ci = 1; ci < Columns.Length; ci++)
                {
                    string col = Columns[ci];
                    if (!NodesEqual(oldCell![col], newCell![col]))
                        results.Add(new MapCellChange { Seat = seat, TileIndex = k, X = k % w, Y = k / w, Field = col, Before = oldCell[col]?.DeepClone(), After = newCell[col]?.DeepClone() });
                }
            }
        }
        return results;
    }

    public static int RunSelfTest(string repoRoot)
    {
        static void Check(bool ok, string msg)
        {
            if (!ok) throw new InvalidOperationException("MapDifferencePort self-test failed: " + msg);
        }
        Check(ReadableFingerprint(14, 3) && ReadableFingerprint(3, 3) && !ReadableFingerprint(2, 3) && !ReadableFingerprint(15, 3), "ReadableFingerprint bounds");
        Check(SeedHidden(new JsonObject { ["WorldSeed"] = null, ["BridgeVersion"] = "0.6.20" }), "null seed valid");
        Check(!SeedHidden(new JsonObject { ["WorldSeed"] = 0, ["BridgeVersion"] = "0.6.20" }), "0.6.20 zero seed rejected");
        Check(SeedHidden(new JsonObject { ["WorldSeed"] = 0, ["BridgeVersion"] = "0.6.16" }), "legacy 0.6.16 zero seed allowed");
        Check(!SeedHidden(new JsonObject { ["BridgeVersion"] = "0.6.20" }), "missing WorldSeed rejected");
        Check(!SeedHidden(new JsonObject { ["WorldSeed"] = 0, ["BridgeVersion"] = "0.6.16\n" }), "trailing newline version rejected");
        string ascii = EnsureAsciiJson(new JsonArray(new JsonObject { ["DistrictName"] = "a<>&+'\u4e2d\u6587", ["n"] = 1 }));
        Check(ascii == "[{\"DistrictName\":\"a<>&+'\\u4e2d\\u6587\",\"n\":1}]", "EnsureAsciiJson Python parity: " + ascii);
        Check(IsTruthyNode(JsonValue.Create("army")) && IsTruthyNode(JsonValue.Create(true)) && !IsTruthyNode(JsonValue.Create(0)), "IsTruthyNode parity");
        Console.WriteLine("[PASS] MapDifferencePort self-test: 8 checks passed");
        return 0;
    }
}
