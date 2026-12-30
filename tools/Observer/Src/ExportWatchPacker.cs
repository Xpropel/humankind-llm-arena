using System.Globalization;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.Observer;

internal sealed class WatchHttpException : Exception
{
    public int StatusCode { get; }

    public WatchHttpException(int statusCode, string message) : base(message)
    {
        StatusCode = statusCode;
    }
}

/// <summary>
/// C# port of tools/Observer/export_watch.py packing, series validation, tile delta encoding,
/// and offline single-CSP HTML rendering.
/// </summary>
internal static class ExportWatchPacker
{
    internal sealed record TileAnchor(string Key, List<JsonArray> OldRows, Dictionary<long, int> Index, int Age, long Width, long Height);

    private static readonly Regex MatchIdRegex = new(@"\A[A-F0-9]{20}\z", RegexOptions.Compiled);
    private static readonly Regex PointKeyRegex = new(@"\A(turn_\d{1,9}|T\d{1,9}-F\d{1,9})\z", RegexOptions.Compiled);
    private static readonly Regex SeriesKeyRegex = new(@"\A[a-f0-9]{24}\z", RegexOptions.Compiled);
    private static readonly Regex LocalHtmlRegex = new(@"\A[\w .()-]+\.html\z", RegexOptions.Compiled);
    private static readonly Regex CspMetaRegex = new(@"<meta\s+http-equiv=""Content-Security-Policy""[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex WatchCssRegex = new(@"<link rel=""stylesheet"" href=""\./watch\.css[^""]*"">", RegexOptions.Compiled);
    private static readonly Regex ResearchLinkRegex = new(@"<a id=""research"" [^\n]+</a>", RegexOptions.Compiled);
    private static readonly Regex RecordingTagRegex = new(@"<script id=""recording"" type=""application/json""></script>", RegexOptions.Compiled);
    private static readonly HashSet<string> SeriesKeySet = new(ExportWatchValidators.SeriesKeys, StringComparer.Ordinal);
    private static readonly HashSet<string> SeriesKeySetNoWar = new(ExportWatchValidators.SeriesKeys.Where(k => k != "warCounter"), StringComparer.Ordinal);

    internal static JsonObject Curve(JsonObject value, string scope, long count, List<JsonObject> points)
    {
        var ids = scope == "god"
            ? Enumerable.Range(0, (int)count).Select(i => (long)i).ToList()
            : new List<long> { long.Parse(scope.AsSpan(1), CultureInfo.InvariantCulture) };
        JsonArray lines = ObserverJson.GetArr(value, "lines") ?? throw new InvalidDataException("Invalid series perspective");
        ObserverJson.Require(value.Count == 2 && ObserverJson.GetStrOrNull(value, "scope") == scope, "Invalid series perspective");
        var gotIds = lines.Select(n => n is JsonObject lo && ObserverJson.IsExactInt(lo["seat"], out long s) ? s : throw new InvalidDataException("Invalid series perspective")).ToList();
        ObserverJson.Require(gotIds.SequenceEqual(ids), "Invalid series perspective");

        var requested = new HashSet<(long Turn, long? Frame)>();
        var nullTurns = new HashSet<long>();
        foreach (JsonObject p in points)
        {
            long t = ExportWatchValidators.ReadLong(p["turn"]);
            long? f = p["frame"] == null ? (long?)null : ExportWatchValidators.ReadLong(p["frame"]);
            requested.Add((t, f));
            if (!f.HasValue) nullTurns.Add(t);
        }

        var outLines = new JsonArray();
        foreach (JsonObject line in lines.OfType<JsonObject>())
        {
            JsonArray pts = ObserverJson.GetArr(line, "points") ?? throw new InvalidDataException("Unexpected measure");
            var samples = new List<JsonObject>();
            foreach (JsonNode? rn in pts)
            {
                if (rn is not JsonObject row || !ObserverJson.IsExactInt(row["turn"], out long rt))
                    throw new InvalidDataException("Unexpected measure");
                long? rf = row["frame"] == null ? (long?)null : (ObserverJson.IsExactInt(row["frame"], out long fv) ? fv : throw new InvalidDataException("Unexpected measure"));
                if (!requested.Contains((rt, rf)) && !nullTurns.Contains(rt))
                    continue;
                var rowKeys = new HashSet<string>(row.Select(kv => kv.Key), StringComparer.Ordinal);
                ObserverJson.Require(rowKeys.SetEquals(SeriesKeySet) || rowKeys.SetEquals(SeriesKeySetNoWar), "Unexpected measure");
                ObserverJson.Require(ObserverJson.IsStr(row["culture"], out _), "Unexpected measure");
                if (row.TryGetPropertyValue("warCounter", out JsonNode? wc) && wc != null)
                    ObserverJson.Require(ObserverJson.IsExactInt(wc, out long wcv) && wcv >= 0 && wcv < count, "Unexpected measure");
                foreach (var kv in row)
                {
                    if (kv.Key == "culture" || kv.Value == null) continue;
                    ObserverJson.Require(ObserverJson.IsNumber(kv.Value, out _, out _), "Unexpected measure");
                }
                var picked = new JsonObject();
                foreach (string k in ExportWatchValidators.SeriesKeys)
                    picked[k] = row.TryGetPropertyValue(k, out JsonNode? val) && val != null ? val.DeepClone() : (JsonNode?)null;
                samples.Add(picked);
            }
            ObserverJson.Require(samples.Count == points.Count, "Series points do not match");
            for (int i = 0; i < samples.Count; i++)
            {
                long pt = ExportWatchValidators.ReadLong(points[i]["turn"]);
                long? pf = points[i]["frame"] == null ? (long?)null : ExportWatchValidators.ReadLong(points[i]["frame"]);
                long st = ExportWatchValidators.ReadLong(samples[i]["turn"]);
                long? sf = samples[i]["frame"] == null ? (long?)null : ExportWatchValidators.ReadLong(samples[i]["frame"]);
                ObserverJson.Require(st == pt && (!pf.HasValue || sf == pf), "Series points do not match");
            }
            outLines.Add(new JsonObject
            {
                ["seat"] = line["seat"]!.DeepClone(),
                ["points"] = new JsonArray(samples.Select(s => (JsonNode)s).ToArray())
            });
        }
        return new JsonObject { ["scope"] = scope, ["lines"] = outLines };
    }

    internal static string Compress(JsonNode value)
    {
        byte[] payload = ObserverJson.Utf8NoBom.GetBytes(ExportWatchValidators.Packed(value));
        using var outMs = new MemoryStream();
        using (var gz = new GZipStream(outMs, CompressionLevel.Optimal, leaveOpen: true))
        {
            gz.Write(payload, 0, payload.Length);
        }
        return Convert.ToBase64String(outMs.ToArray());
    }

    internal static JsonObject TilePacket(JsonObject frame, string pointKey, Dictionary<string, TileAnchor> anchors)
    {
        string scope = ObserverJson.GetStrOrNull(frame, "scope") ?? throw new InvalidDataException("Invalid scope");
        JsonArray tiles = ObserverJson.GetArr(frame, "tiles") ?? throw new InvalidDataException("Invalid tiles");
        long width = ExportWatchValidators.ReadLong(frame["width"]);
        long height = ExportWatchValidators.ReadLong(frame["height"]);
        var curRows = tiles.Select(n => (JsonArray)n!).ToList();

        if (anchors.TryGetValue(scope, out TileAnchor? anchor) &&
            anchor.Age < 20 && anchor.Width == width && anchor.Height == height)
        {
            var packet = new JsonArray();
            int unchanged = 0;
            foreach (JsonArray row in curRows)
            {
                long id = ExportWatchValidators.ReadLong(row[0]);
                if (!anchor.Index.TryGetValue(id, out int oldIdx) || !TileRowsEqual(anchor.OldRows[oldIdx], row))
                {
                    packet.Add(row.DeepClone());
                }
                else
                {
                    unchanged++;
                    if (packet.Count > 0 && packet[packet.Count - 1] is JsonArray prev && prev.Count == 2)
                    {
                        long start = ExportWatchValidators.ReadLong(prev[0]);
                        long len = ExportWatchValidators.ReadLong(prev[1]);
                        if (start + len == oldIdx)
                        {
                            prev[1] = len + 1;
                            continue;
                        }
                    }
                    packet.Add(new JsonArray(oldIdx, 1));
                }
            }
            if (unchanged > curRows.Count / 3 && packet.Count < curRows.Count * 0.85)
            {
                var result = new JsonObject();
                foreach (var kv in frame)
                {
                    if (kv.Key != "tiles") result[kv.Key] = kv.Value == null ? (JsonNode?)null : kv.Value.DeepClone();
                }
                result["tileSource"] = anchor.Key;
                result["tileCount"] = curRows.Count;
                result["tileRows"] = packet;

                var restored = new List<JsonArray>(curRows.Count);
                foreach (JsonNode? entry in packet)
                {
                    var arr = (JsonArray)entry!;
                    if (arr.Count == 2)
                    {
                        int start = (int)ExportWatchValidators.ReadLong(arr[0]);
                        int len = (int)ExportWatchValidators.ReadLong(arr[1]);
                        for (int i = 0; i < len; i++) restored.Add(anchor.OldRows[start + i]);
                    }
                    else
                    {
                        restored.Add(arr);
                    }
                }
                ObserverJson.Require(restored.Count == curRows.Count, "Changed tile data while packing");
                for (int i = 0; i < curRows.Count; i++)
                    ObserverJson.Require(TileRowsEqual(restored[i], curRows[i]), "Changed tile data while packing");
                anchors[scope] = anchor with { Age = anchor.Age + 1 };
                return result;
            }
        }

        var index = new Dictionary<long, int>(curRows.Count);
        var clonedRows = new List<JsonArray>(curRows.Count);
        for (int i = 0; i < curRows.Count; i++)
        {
            clonedRows.Add((JsonArray)curRows[i].DeepClone());
            index[ExportWatchValidators.ReadLong(curRows[i][0])] = i;
        }
        anchors[scope] = new TileAnchor(pointKey, clonedRows, index, 0, width, height);
        return frame;
    }

    internal static JsonObject Build(
        List<JsonObject> matches,
        Func<string, Dictionary<string, string?>, JsonNode> fetch,
        long? first = null,
        long? last = null,
        int stride = 1,
        string? initial = null)
    {
        ObserverJson.Require(stride > 0, "Invalid interval");
        var catalogMatches = new JsonArray();
        var pointsMap = new JsonObject();
        var framesMap = new JsonObject();
        var seriesMap = new JsonObject();

        foreach (JsonObject m in matches)
        {
            string src = ObserverJson.GetStrOrNull(m, "id") ?? string.Empty;
            ObserverJson.Require(!ObserverJson.GetBoolOrFalse(m, "live") && MatchIdRegex.IsMatch(src) && !pointsMap.ContainsKey(src),
                "Select a unique recorded match");
            long count = ExportWatchValidators.ReadLong(m["count"]);
            ObserverJson.Require(count >= 0 && count <= 10, "Invalid seat count");
            JsonArray rawPoints = fetch("points", new() { ["source"] = src }) as JsonArray
                ?? throw new InvalidDataException("Expected points array");
            var filtered = new List<JsonObject>();
            foreach (JsonNode? pn in rawPoints)
            {
                if (pn is not JsonObject po || !ObserverJson.IsExactInt(po["turn"], out long pt)) continue;
                if ((first.HasValue && pt < first.Value) || (last.HasValue && pt > last.Value)) continue;
                filtered.Add(ObserverJson.Pick(po, ExportWatchValidators.PointKeys));
            }
            var points = new List<JsonObject>();
            for (int i = 0; i < filtered.Count; i += stride) points.Add(filtered[i]);
            ObserverJson.Require(points.Count > 0, "No records in that range");

            var anchors = new Dictionary<string, TileAnchor>(StringComparer.Ordinal);
            foreach (JsonObject p in points)
            {
                string key = ObserverJson.GetStrOrNull(p, "key") ?? string.Empty;
                ObserverJson.Require(PointKeyRegex.IsMatch(key), "Invalid recording index");
                JsonArray seatArr = ObserverJson.GetArr(p, "seats") ?? throw new InvalidDataException("Invalid seat list");
                var scopes = new List<string>();
                if (ObserverJson.GetBoolOrFalse(p, "god")) scopes.Add("god");
                foreach (JsonNode? sn in seatArr)
                {
                    ObserverJson.Require(ObserverJson.IsExactInt(sn, out long si) && si >= 0 && si < count, "Invalid seat list");
                    scopes.Add("e" + si.ToString(CultureInfo.InvariantCulture));
                }
                foreach (string scope in scopes)
                {
                    string blobKey = src + "/" + key + "/" + scope;
                    ObserverJson.Require(!framesMap.ContainsKey(blobKey), "Repeated recording");
                    JsonObject frame = fetch("frame", new() { ["source"] = src, ["point"] = key, ["scope"] = scope }) as JsonObject
                        ?? throw new InvalidDataException("Expected frame object");
                    ExportWatchValidators.Validate(frame, p, scope, count);
                    framesMap[blobKey] = Compress(TilePacket(frame, key, anchors));
                }
            }

            string state = ObserverJson.GetStrOrNull(m, "state") ?? string.Empty;
            var allScopes = new List<string> { "god" };
            for (int s = 0; s < count; s++) allScopes.Add("e" + s.ToString(CultureInfo.InvariantCulture));
            if (state == "SaveSeries")
            {
                foreach (string scope in allScopes)
                {
                    JsonObject rawSeries = fetch("series", new() { ["source"] = src, ["scope"] = scope }) as JsonObject
                        ?? throw new InvalidDataException("Expected series object");
                    seriesMap[src + "/" + scope] = Compress(Curve(rawSeries, scope, count, points));
                }
            }
            else if (points.All(p => p["frame"] == null))
            {
                foreach (string scope in allScopes)
                {
                    JsonObject rawSeries;
                    try
                    {
                        rawSeries = fetch("series", new() { ["source"] = src, ["scope"] = scope }) as JsonObject
                            ?? throw new InvalidDataException("Expected series object");
                    }
                    catch (WatchHttpException ex) when (ex.StatusCode == 404)
                    {
                        continue;
                    }
                    seriesMap[src + "/" + scope] = Compress(Curve(rawSeries, scope, count, points));
                }
            }

            pointsMap[src] = new JsonArray(points.Select(p => (JsonNode)p).ToArray());
            JsonObject info = ObserverJson.Pick(m, ExportWatchValidators.MatchKeys);
            info["first"] = points[0]["turn"]!.DeepClone();
            info["last"] = points[points.Count - 1]["turn"]!.DeepClone();
            string sKey = ObserverJson.GetStrOrNull(m, "seriesKey") ?? string.Empty;
            if (state == "SaveSeries" && SeriesKeyRegex.IsMatch(sKey)) info["seriesKey"] = sKey;
            catalogMatches.Add(info);
        }

        ObserverJson.Require(framesMap.Count > 0, "No playable samples");
        var data = new JsonObject
        {
            ["catalog"] = new JsonObject { ["live"] = null, ["matches"] = catalogMatches },
            ["points"] = pointsMap,
            ["frames"] = framesMap,
            ["series"] = seriesMap
        };
        if (!string.IsNullOrEmpty(initial))
        {
            string firstId = matches[0]["id"]!.GetValue<string>();
            JsonArray pts = (JsonArray)pointsMap[firstId]!;
            ObserverJson.Require(pts.OfType<JsonObject>().Any(p => ObserverJson.GetStrOrNull(p, "key") == initial),
                "Unknown first sample");
            data["initial"] = initial;
        }
        return data;
    }

    private static string? LocalLink(JsonObject data, string field)
    {
        if (data[field] == null) return null;
        string? file = ObserverJson.GetStrOrNull(data, field);
        ObserverJson.Require(file != null && (file.Length == 0 || LocalHtmlRegex.IsMatch(file)),
            "Use a local HTML filename for " + field + ".");
        return file;
    }

    internal static string Render(JsonObject data, string staticDir)
    {
        string Read(string name) => File.ReadAllText(Path.Combine(staticDir, name), ObserverJson.Utf8NoBom);
        string html = Read("index.html");
        const string policy = "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; img-src data:; connect-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'\">";
        _ = LocalLink(data, "editorFile");
        string? resultsFile = LocalLink(data, "resultsFile");
        string blob = ExportWatchValidators.Packed(data)
            .Replace("<", "\\u003c", StringComparison.Ordinal)
            .Replace(">", "\\u003e", StringComparison.Ordinal)
            .Replace("&", "\\u0026", StringComparison.Ordinal)
            .Replace("\u2028", "\\u2028", StringComparison.Ordinal)
            .Replace("\u2029", "\\u2029", StringComparison.Ordinal);

        string Patch(string input, Regex re, string replacement)
        {
            int hits = 0;
            string updated = re.Replace(input, _ => { hits++; return replacement; });
            ObserverJson.Require(hits == 1, "Incompatible Watch template");
            return updated;
        }

        html = Patch(html, CspMetaRegex, policy);
        html = Patch(html, WatchCssRegex, "<style>\n" + Read("watch.css") + "\n</style>");
        string link = "<span id=\"research\" hidden></span>";

        if (!string.IsNullOrEmpty(resultsFile))
        {

            string url = "./" + Uri.EscapeDataString(resultsFile);
            link = "<a id=\"research\" href=\"" + url + "\" title=\"Compare seats before and after handoff\" aria-label=\"View scenario results\"><span data-icon=\"chart\"></span>Scenario results</a>";
        }
        html = Patch(html, ResearchLinkRegex, link);
        html = Patch(html, RecordingTagRegex, "<script id=\"recording\" type=\"application/json\">" + blob + "</script>");
        foreach (string script in new[] { "watch-map.js", "watch-series.js", "watch-journal.js", "watch.js" })
        {
            string js = Read(script);
            ObserverJson.Require(!js.ToLowerInvariant().Contains("</script", StringComparison.Ordinal), "Unsafe script contents");
            var re = new Regex(@"<script src=""\./" + Regex.Escape(script) + @"[^""]*""></script>");
            html = Patch(html, re, "<script>\n" + js + "\n</script>");
        }
        return html;
    }

    private static bool TileRowsEqual(JsonArray a, JsonArray b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            string sa = a[i]?.ToJsonString(ExportWatchValidators.CompactJson) ?? "null";
            string sb = b[i]?.ToJsonString(ExportWatchValidators.CompactJson) ?? "null";
            if (sa != sb) return false;
        }
        return true;
    }
}
