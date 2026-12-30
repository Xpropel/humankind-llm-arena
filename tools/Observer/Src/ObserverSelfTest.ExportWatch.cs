using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.Observer;

internal static partial class ObserverSelfTest
{
    private static void RunExportWatchTests(Action<bool, string> check)
    {
        // 0. Exact integer guard rejects bool, float, and string scalars.
        check(!ObserverJson.IsExactInt(JsonValue.Create(true), out _) &&
              !ObserverJson.IsExactInt(JsonValue.Create(2.0), out _) &&
              !ObserverJson.IsExactInt(JsonNode.Parse("2.0"), out _) &&
              !ObserverJson.IsExactInt(JsonValue.Create("2"), out _) &&
              ObserverJson.IsExactInt(JsonValue.Create(2), out long iv) && iv == 2,
            "export_watch IsExactInt rejects bool/float/string");

        // 1. R24: Curve accepts null-frame LLM turn archive & rejects concrete SaveSeries frame mismatch.
        var ptsTurns = new List<JsonObject> { MakePoint(1, null), MakePoint(2, null) };
        var seriesNull = new JsonObject
        {
            ["scope"] = "e0",
            ["lines"] = new JsonArray(new JsonObject
            {
                ["seat"] = 0,
                ["points"] = new JsonArray(MakeMeasure(1, null, 10), MakeMeasure(2, null, 20))
            })
        };
        JsonObject curved = ExportWatchPacker.Curve(seriesNull, "e0", 2, ptsTurns);
        JsonArray cPts = curved["lines"]![0]!["points"]!.AsArray();
        check(cPts.Count == 2 && cPts[0]!["frame"] == null && cPts[1]!["frame"] == null,
            "export_watch R24 curve accepts null-frame turn archive");

        var ptsSave = new List<JsonObject> { MakePoint(1, 25), MakePoint(2, 35) };
        check(ThrowsInvalidData(() => ExportWatchPacker.Curve(seriesNull, "e0", 2, ptsSave)),
            "export_watch R24 curve rejects concrete frame mismatch");

        // 2. R24: Build packs gzip+base64 series for completed LLM turn archive.
        const string matchId = "ABCDEF0123456789ABCD";
        JsonObject match = MakeMatch(matchId);
        var points = new JsonArray(MakePoint(1, null), MakePoint(2, null));
        JsonNode FetchValid(string kind, Dictionary<string, string?> p)
        {
            if (kind == "points") return points.DeepClone();
            if (kind == "frame")
            {
                long turn = long.Parse(p["point"]!.Split('_')[1]);
                return MakeValidFrame(p["scope"]!, turn);
            }
            if (kind == "series")
            {
                string sc = p["scope"]!;
                long[] ids = sc == "god" ? new long[] { 0, 1 } : new[] { long.Parse(sc.Substring(1)) };
                var lines = new JsonArray();
                foreach (long s in ids)
                {
                    lines.Add(new JsonObject
                    {
                        ["seat"] = s,
                        ["points"] = new JsonArray(MakeMeasure(1, null, 100 + s), MakeMeasure(2, null, 150 + s))
                    });
                }
                return new JsonObject { ["scope"] = sc, ["lines"] = lines };
            }
            throw new InvalidOperationException("Unexpected route: " + kind);
        }

        JsonObject bundle = ExportWatchPacker.Build(new List<JsonObject> { match }, FetchValid);
        bool r24BundleOk = true;
        foreach (string sc in new[] { "god", "e0", "e1" })
        {
            string b64 = bundle["series"]![matchId + "/" + sc]!.GetValue<string>();
            JsonObject dec = GunzipJson(b64);
            JsonArray dp = dec["lines"]![0]!["points"]!.AsArray();
            if (ObserverJson.GetStrOrNull(dec, "scope") != sc || dp[0]!["frame"] != null || dp[1]!["frame"] != null)
                r24BundleOk = false;
        }
        check(r24BundleOk, "export_watch R24 build packs null-frame series for god/e0/e1");

        // 3. R29: Build skips 404 series while propagating 500 HTTP and runtime errors.
        JsonObject bundle404 = ExportWatchPacker.Build(new List<JsonObject> { (JsonObject)match.DeepClone() }, (k, p) =>
        {
            if (k == "series" && p["scope"] == "e1") throw new WatchHttpException(404, "Not Found");
            return FetchValid(k, p);
        });
        JsonObject ser404 = bundle404["series"]!.AsObject();
        check(ser404.ContainsKey(matchId + "/god") && ser404.ContainsKey(matchId + "/e0") && !ser404.ContainsKey(matchId + "/e1"),
            "export_watch R29 build skips 404 series");

        bool got500 = false;
        try
        {
            ExportWatchPacker.Build(new List<JsonObject> { (JsonObject)match.DeepClone() }, (k, p) =>
            {
                if (k == "series") throw new WatchHttpException(500, "Server Error");
                return FetchValid(k, p);
            });
        }
        catch (WatchHttpException ex) when (ex.StatusCode == 500) { got500 = true; }
        bool gotRuntime = false;
        try
        {
            ExportWatchPacker.Build(new List<JsonObject> { (JsonObject)match.DeepClone() }, (k, p) =>
            {
                if (k == "series") throw new InvalidOperationException("corrupt series");
                return FetchValid(k, p);
            });
        }
        catch (InvalidOperationException) { gotRuntime = true; }
        check(got500 && gotRuntime, "export_watch R29 propagates HTTP 500 and runtime errors");

        // 4. R29: Render emits single offline CSP meta tag without competing script-src 'self'.
        string? staticDir = FindWatchStaticDir();
        if (staticDir != null)
        {
            var emptyData = new JsonObject
            {
                ["catalog"] = new JsonObject { ["live"] = null, ["matches"] = new JsonArray() },
                ["points"] = new JsonObject(),
                ["frames"] = new JsonObject(),
                ["series"] = new JsonObject()
            };
            string html = ExportWatchPacker.Render(emptyData, staticDir);
            var cspTags = Regex.Matches(html, @"<meta\s+http-equiv=""Content-Security-Policy""[^>]*>", RegexOptions.IgnoreCase);
            string tag = cspTags.Count == 1 ? cspTags[0].Value : string.Empty;
            check(cspTags.Count == 1 &&
                  tag.Contains("script-src 'unsafe-inline'", StringComparison.Ordinal) &&
                  tag.Contains("default-src 'none'", StringComparison.Ordinal) &&
                  tag.Contains("connect-src 'none'", StringComparison.Ordinal) &&
                  tag.Contains("form-action 'none'", StringComparison.Ordinal) &&
                  !html.Contains("script-src 'self'", StringComparison.Ordinal),
                "export_watch R29 render emits single offline CSP");

            bool localOnly = true;
            foreach (string field in new[] { "editorFile", "resultsFile" })
            {
                foreach (string bad in new[] { "..", "../edit.html", @"..\edit.html", "/edit.html",
                    @"C:\test.html", "edit.html?x=1", "edit.js", "data:text/html,noop", "edit.html\n" })
                {
                    emptyData[field] = bad;
                    try { ExportWatchPacker.Render(emptyData, staticDir); localOnly = false; }
                    catch (InvalidDataException e) { localOnly &= e.Message.Contains(field, StringComparison.Ordinal); }
                }
                emptyData[field] = "Report \u03B1 (1).html";
            }
            string linked = ExportWatchPacker.Render(emptyData, staticDir);
            check(localOnly && linked.Contains("Report%20%CE%B1%20%281%29.html", StringComparison.Ordinal) &&
                linked.Contains("Scenario results", StringComparison.Ordinal) &&
                linked.Contains("connect-src 'none'", StringComparison.Ordinal),
                "export_watch R290 limits both links to local HTML names and keeps offline CSP");
        }
        else
        {
            check(false, "export_watch R29 render located wwwroot");
        }

        // 5. MR26: podium tieBreakAuditBadge validation and pack round-trip.
        const string badgeA = "truncated-tie-order-differs-from-decimal";
        const string badgeB = "native-order-differs-from-truncated-tie-rule";
        var standings = new JsonArray(
            new JsonObject { ["seat"] = 1, ["fame"] = 1200.9 },
            new JsonObject { ["seat"] = 0, ["fame"] = 1200.1 });
        bool podValidOk = true;
        foreach (JsonObject pod in new[]
        {
            new JsonObject { ["turn"] = 2, ["standings"] = standings.DeepClone() },
            new JsonObject { ["turn"] = 2, ["standings"] = standings.DeepClone(), ["tieBreakAuditBadge"] = null },
            new JsonObject { ["turn"] = 2, ["standings"] = standings.DeepClone(), ["tieBreakAuditBadge"] = badgeA },
            new JsonObject { ["turn"] = 3, ["standings"] = standings.DeepClone(), ["tieBreakAuditBadge"] = badgeB }
        })
        {
            JsonObject f = MakeValidFrame("god", 2);
            f["podium"] = pod;
            ExportWatchValidators.Validate(f, MakePoint(2, null), "god", 2);
            ExportWatchValidators.Packed(f);
        }
        string[] badPodiums =
        {
            "{\"turn\":2,\"standings\":[{\"seat\":1,\"fame\":1200.9},{\"seat\":0,\"fame\":1200.1}],\"tieBreakAuditBadge\":\"unknown\"}",
            "{\"turn\":2,\"standings\":[{\"seat\":1,\"fame\":1200.9},{\"seat\":0,\"fame\":1200.1}],\"tieBreakAuditBadge\":\"\"}",
            "{\"turn\":2,\"standings\":[{\"seat\":1,\"fame\":1200.9},{\"seat\":0,\"fame\":1200.1}],\"tieBreakAuditBadge\":123}",
            "{\"turn\":2,\"standings\":[{\"seat\":1,\"fame\":1200.9},{\"seat\":0,\"fame\":1200.1}],\"tieBreakAuditBadge\":true}",
            "{\"turn\":2,\"standings\":[{\"seat\":1,\"fame\":1200.9},{\"seat\":0,\"fame\":1200.1}],\"tieBreakAuditBadge\":[]}",
            "{\"turn\":2,\"standings\":[{\"seat\":1,\"fame\":1200.9},{\"seat\":0,\"fame\":1200.1}],\"tieBreakAuditBadge\":{}}",
            "{\"standings\":[{\"seat\":1,\"fame\":1200.9},{\"seat\":0,\"fame\":1200.1}]}",
            "{\"turn\":2,\"tieBreakAuditBadge\":null}",
            "{\"turn\":2,\"standings\":[{\"seat\":1,\"fame\":1200.9},{\"seat\":0,\"fame\":1200.1}],\"extra\":1}"
        };
        foreach (string rawPod in badPodiums)
        {
            JsonObject f = MakeValidFrame("god", 2);
            f["podium"] = JsonNode.Parse(rawPod);
            if (!ThrowsInvalidData(() => ExportWatchValidators.Validate(f, MakePoint(2, null), "god", 2))) podValidOk = false;
        }
        JsonObject nonGodPod = MakeValidFrame("e0", 2);
        nonGodPod["podium"] = new JsonObject { ["turn"] = 2, ["standings"] = standings.DeepClone(), ["tieBreakAuditBadge"] = badgeA };
        if (!ThrowsInvalidData(() => ExportWatchValidators.Validate(nonGodPod, MakePoint(2, null), "e0", 2))) podValidOk = false;
        JsonObject podBundle = ExportWatchPacker.Build(new List<JsonObject> { (JsonObject)match.DeepClone() }, (k, p) =>
        {
            JsonNode res = FetchValid(k, p);
            if (k == "frame" && p["scope"] == "god" && p["point"] == "turn_0002")
                res["podium"] = new JsonObject { ["turn"] = 2, ["standings"] = standings.DeepClone(), ["tieBreakAuditBadge"] = badgeA };
            return res;
        });
        JsonObject decPod = GunzipJson(podBundle["frames"]![matchId + "/turn_0002/god"]!.GetValue<string>());
        check(podValidOk && ObserverJson.GetStrOrNull(decPod["podium"]!.AsObject(), "tieBreakAuditBadge") == badgeA,
            "export_watch MR26 podium tieBreakAuditBadge validation and pack");

        // 6. MR27: lateGame FoW, type, bounds, NaN/Inf, and pack tests.
        JsonObject lgGodFrame = MakeValidFrame("god", 12);
        lgGodFrame["lateGame"] = JsonNode.Parse(
            "{\"nuclearStrikes\":[{\"instigator\":0,\"target\":1,\"at\":1,\"radius\":2,\"turnLaunched\":10,\"turnToTrigger\":14,\"canceled\":false,\"isCanceled\":false,\"turnsUntilDetonation\":2},{\"instigator\":0,\"target\":1,\"at\":null,\"turnToTrigger\":null,\"turnsUntilDetonation\":null}],\"congress\":{\"snapshotKnown\":true,\"activeCivicName\":\"Civic_Freedom\",\"civicBallotCount\":3},\"airAndMissiles\":{\"ownSquadrons\":4,\"visibleForeignSquadrons\":null},\"stealth\":null}");
        ExportWatchValidators.Validate(lgGodFrame, MakePoint(12, null), "god", 2);

        JsonObject lgE0Frame = MakeFoggedE0Frame(12);
        lgE0Frame["lateGame"] = JsonNode.Parse(
            "{\"nuclearStrikes\":[{\"instigator\":0,\"target\":1,\"at\":0,\"turnToTrigger\":15,\"canceled\":false,\"isCanceled\":false,\"turnsUntilDetonation\":3}],\"congress\":{\"activeCivicName\":\"\",\"activeCivicState\":\"\"},\"airAndMissiles\":{\"ownSquadrons\":2},\"stealth\":{\"ownStealthArmies\":1,\"ownAgentHardCap\":4.0,\"ownStealthDetectionBonus\":-0.5}}");
        ExportWatchValidators.Validate(lgE0Frame, MakePoint(12, null), "e0", 2);

        string[] badGodLate =
        {
            "null", "[]", "\"invalid\"", "1", "true", "{\"extra\":1}", "{\"stealth\":{\"ownStealthArmies\":1}}", "{\"stealth\":true}",
            "{\"nuclearStrikes\":{}}", "{\"nuclearStrikes\":[\"bad\"]}", "{\"nuclearStrikes\":[{\"extra\":1}]}",
            "{\"nuclearStrikes\":[{\"instigator\":2}]}", "{\"nuclearStrikes\":[{\"target\":true}]}",
            "{\"nuclearStrikes\":[{\"at\":2}]}", "{\"nuclearStrikes\":[{\"radius\":-1}]}",
            "{\"nuclearStrikes\":[{\"turnLaunched\":-1}]}", "{\"nuclearStrikes\":[{\"turnToTrigger\":-1}]}",
            "{\"nuclearStrikes\":[{\"turnsUntilDetonation\":true}]}", "{\"nuclearStrikes\":[{\"turnsUntilDetonation\":2.0}]}",
            "{\"nuclearStrikes\":[{\"turnsUntilDetonation\":\"2\"}]}", "{\"nuclearStrikes\":[{\"turnsUntilDetonation\":-3}]}",
            "{\"nuclearStrikes\":[{\"turnToTrigger\":4,\"turnsUntilDetonation\":-1}]}",
            "{\"nuclearStrikes\":[{\"turnToTrigger\":null,\"turnsUntilDetonation\":1}]}",
            "{\"nuclearStrikes\":[{\"canceled\":true,\"isCanceled\":false}]}",
            "{\"nuclearStrikes\":[{\"canceled\":null,\"isCanceled\":false}]}",
            "{\"nuclearStrikes\":[{\"canceled\":1}]}", "{\"nuclearStrikes\":[{\"isCanceled\":\"true\"}]}",
            "{\"congress\":[]}", "{\"congress\":{\"extra\":true}}", "{\"congress\":{\"snapshotKnown\":1}}",
            "{\"congress\":{\"civicBallotCount\":-1}}", "{\"congress\":{\"activeCrisisCount\":false}}",
            "{\"congress\":{\"activeCivicName\":\"Bad\\nName\"}}",
            "{\"congress\":{\"activeCivicState\":\"" + new string('x', 129) + "\"}}",
            "{\"airAndMissiles\":[]}", "{\"airAndMissiles\":{\"extra\":0}}",
            "{\"airAndMissiles\":{\"ownSquadrons\":-1}}", "{\"airAndMissiles\":{\"visibleMissileSilos\":true}}"
        };
        bool lgRejectOk = true;
        foreach (string rawLg in badGodLate)
        {
            JsonObject f = MakeValidFrame("god", 2);
            f["lateGame"] = JsonNode.Parse(rawLg);
            if (!ThrowsInvalidData(() => ExportWatchValidators.Validate(f, MakePoint(2, null), "god", 2))) lgRejectOk = false;
        }
        JsonObject nanStealth = MakeFoggedE0Frame(2);
        nanStealth["lateGame"] = new JsonObject { ["stealth"] = new JsonObject { ["ownAgentHardCap"] = JsonValue.Create(double.NaN) } };
        JsonObject infStealth = MakeFoggedE0Frame(2);
        infStealth["lateGame"] = new JsonObject { ["stealth"] = new JsonObject { ["ownStealthDetectionBonus"] = JsonValue.Create(double.PositiveInfinity) } };
        JsonObject fogStrike = MakeFoggedE0Frame(2);
        fogStrike["lateGame"] = JsonNode.Parse("{\"nuclearStrikes\":[{\"instigator\":0,\"target\":1,\"at\":1,\"turnsUntilDetonation\":1}]}");
        string[] badE0Late =
        {
            "{\"stealth\":[]}", "{\"stealth\":{\"extra\":1}}", "{\"stealth\":{\"ownStealthArmies\":-1}}",
            "{\"stealth\":{\"anonymousStealthSightings\":true}}", "{\"stealth\":{\"ownAgentCount\":false}}"
        };
        foreach (string rawE0 in badE0Late)
        {
            JsonObject f = MakeFoggedE0Frame(2);
            f["lateGame"] = JsonNode.Parse(rawE0);
            if (!ThrowsInvalidData(() => ExportWatchValidators.Validate(f, MakePoint(2, null), "e0", 2))) lgRejectOk = false;
        }
        if (!ThrowsInvalidData(() => ExportWatchValidators.Validate(nanStealth, MakePoint(2, null), "e0", 2)) ||
            !ThrowsInvalidData(() => ExportWatchValidators.Validate(infStealth, MakePoint(2, null), "e0", 2)) ||
            !ThrowsInvalidData(() => ExportWatchValidators.Validate(fogStrike, MakePoint(2, null), "e0", 2)))
            lgRejectOk = false;

        JsonObject lgMatch = MakeMatch(matchId);
        lgMatch["first"] = 2; lgMatch["last"] = 2; lgMatch["calls"] = 2;
        var lgPts = new JsonArray(MakePoint(2, null));
        JsonNode FetchLg(string k, Dictionary<string, string?> p, long e0At)
        {
            if (k == "points") return lgPts.DeepClone();
            if (k == "frame")
            {
                string sc = p["scope"]!;
                JsonObject f = sc == "e0" ? MakeFoggedE0Frame(2) : MakeValidFrame(sc, 2);
                long atVal = sc == "e0" ? e0At : 1;
                f["lateGame"] = new JsonObject
                {
                    ["nuclearStrikes"] = new JsonArray(new JsonObject
                    {
                        ["instigator"] = 0, ["target"] = 1, ["at"] = atVal,
                        ["turnToTrigger"] = 4, ["turnsUntilDetonation"] = 2,
                        ["canceled"] = false, ["isCanceled"] = false
                    })
                };
                return f;
            }
            return new JsonObject { ["scope"] = p["scope"]!, ["lines"] = new JsonArray() };
        }
        JsonObject lgPack = ExportWatchPacker.Build(new List<JsonObject> { lgMatch }, (k, p) =>
        {
            if (k == "series") throw new WatchHttpException(404, "missing");
            return FetchLg(k, p, 0);
        });
        JsonObject decLg = GunzipJson(lgPack["frames"]![matchId + "/turn_0002/e0"]!.GetValue<string>());
        bool fogPackBlocked = ThrowsInvalidData(() => ExportWatchPacker.Build(new List<JsonObject> { (JsonObject)lgMatch.DeepClone() }, (k, p) =>
        {
            if (k == "series") throw new WatchHttpException(404, "missing");
            return FetchLg(k, p, 1);
        }));
        check(lgRejectOk && ExportWatchValidators.ReadLong(decLg["lateGame"]!["nuclearStrikes"]![0]!["at"]) == 0 && fogPackBlocked,
            "export_watch MR27 lateGame validation, FoW rejection, and pack");

        // 7. TilePacket run-length delta packing round-trip.
        var anchors = new Dictionary<string, ExportWatchPacker.TileAnchor>(StringComparer.Ordinal);
        JsonObject tFrame1 = MakeValidFrame("god", 1);
        tFrame1["width"] = 12; tFrame1["height"] = 1;
        var tiles1 = new JsonArray();
        for (int i = 0; i < 12; i++) tiles1.Add(new JsonArray(i, 0, 1, 0, 0, 0, 0, 0));
        tFrame1["tiles"] = tiles1;
        JsonObject tFrame2 = (JsonObject)tFrame1.DeepClone();
        tFrame2["turn"] = 2;
        tFrame2["tiles"]![5]![3] = 1;
        JsonObject p1 = ExportWatchPacker.TilePacket(tFrame1, "turn_0001", anchors);
        JsonObject p2 = ExportWatchPacker.TilePacket(tFrame2, "turn_0002", anchors);
        check(p1.ContainsKey("tiles") && ObserverJson.GetStrOrNull(p2, "tileSource") == "turn_0001" &&
              ExportWatchValidators.ReadLong(p2["tileCount"]) == 12 && p2.ContainsKey("tileRows"),
            "export_watch TilePacket delta encoding and round-trip");

        // 8. R28 + SR23: U+2028/U+2029/</script> escaping, non-array blockers, and trailing-\n scope/activity rejection.
        if (staticDir != null)
        {
            var escData = new JsonObject
            {
                ["matches"] = new JsonArray(new JsonObject { ["id"] = "M1", ["title"] = "line\u2028sep\u2029end</script>" }),
                ["points"] = new JsonObject(), ["frames"] = new JsonObject(), ["series"] = new JsonObject()
            };
            string escHtml = ExportWatchPacker.Render(escData, staticDir);
            check(!escHtml.Contains('\u2028') && !escHtml.Contains('\u2029') &&
                  escHtml.Contains("\\u2028", StringComparison.Ordinal) &&
                  escHtml.Contains("\\u2029", StringComparison.Ordinal) &&
                  escHtml.Contains("\\u003c/script\\u003e", StringComparison.OrdinalIgnoreCase),
                "export_watch R28 escapes U+2028, U+2029, and </script> in inline JSON");
        }
        JsonObject badBlockers = MakeValidFrame("e0", 2);
        badBlockers["seats"]![1]!["blockers"] = "leak";
        JsonObject badScopeNl = MakeValidFrame("e0", 2);
        badScopeNl["scope"] = "e0\n";
        JsonObject badActNl = MakeValidFrame("god", 2);
        badActNl["activity"]!.AsArray().Add(new JsonObject { ["seat"] = 0, ["round"] = 1, ["name"] = "move_army\n", ["outcome"] = "ok", ["at"] = 0 });
        check(ThrowsInvalidData(() => ExportWatchValidators.Validate(badBlockers, MakePoint(2, null), "e0", 2)) &&
              ThrowsInvalidData(() => ExportWatchValidators.Validate(badScopeNl, MakePoint(2, null), "e0\n", 2)) &&
              ThrowsInvalidData(() => ExportWatchValidators.Validate(badActNl, MakePoint(2, null), "god", 2)),
            "export_watch SR23 rejects non-array opponent blockers and trailing-newline scope/activity");
    }

    private static JsonObject MakePoint(long turn, long? frame) => new()
    {
        ["key"] = $"turn_{turn:D4}",
        ["turn"] = turn,
        ["frame"] = frame.HasValue ? JsonValue.Create(frame.Value) : (JsonNode?)null,
        ["god"] = true,
        ["seats"] = new JsonArray(0, 1)
    };

    private static JsonObject MakeMatch(string id) => new()
    {
        ["id"] = id, ["title"] = "LLM Run", ["date"] = "2026-12-17T00:00:00Z", ["state"] = "Completed",
        ["count"] = 2, ["players"] = new JsonArray(0, 1), ["models"] = new JsonArray("m0", "m1"),
        ["first"] = 1, ["last"] = 2, ["calls"] = 4, ["live"] = false
    };

    private static JsonObject MakeMeasure(long turn, long? frame, double fame)
    {
        var row = new JsonObject();
        foreach (string k in ExportWatchValidators.SeriesKeys) row[k] = null;
        row["turn"] = turn;
        row["frame"] = frame.HasValue ? JsonValue.Create(frame.Value) : (JsonNode?)null;
        row["era"] = 1;
        row["culture"] = "Babylon";
        row["fame"] = fame;
        row["money"] = 50.0;
        row["warCounter"] = 0;
        return row;
    }

    private static JsonObject MakeValidFrame(string scope, long turn)
    {
        long seat = scope == "god" ? 0 : long.Parse(scope.Substring(1));
        var seats = new JsonArray();
        for (int i = 0; i < 2; i++)
        {
            bool visible = scope == "god" || i == seat;
            seats.Add(new JsonObject
            {
                ["id"] = i, ["participant"] = visible,
                ["fame"] = visible ? JsonValue.Create(100.0 + turn) : (JsonNode?)null,
                ["rank"] = scope == "god" ? JsonValue.Create(i) : (JsonNode?)null,
                ["money"] = visible ? JsonValue.Create(50.0) : (JsonNode?)null,
                ["net"] = null, ["science"] = null, ["influence"] = null, ["population"] = null,
                ["cities"] = null, ["armies"] = null, ["stars"] = null, ["needed"] = null,
                ["air"] = null, ["ready"] = null, ["blockers"] = new JsonArray(),
                ["nextCulture"] = null, ["confirmed"] = null, ["control"] = null,
                ["reputation"] = null, ["exchanges"] = null, ["warCounter"] = null
            });
        }
        return new JsonObject
        {
            ["scope"] = scope, ["turn"] = turn, ["frame"] = turn * 10, ["width"] = 2, ["height"] = 1, ["wrap"] = false,
            ["coverage"] = scope == "god" ? "world" : "player", ["phase"] = "SandboxState_TurnMain", ["end"] = null,
            ["terrain"] = new JsonArray("Prairie"), ["labels"] = new JsonArray(""),
            ["tiles"] = new JsonArray(new JsonArray(0, 0, 1, 0, 0, 0, 0, 0), new JsonArray(1, 0, 1, 1, 0, 0, 0, 0)),
            ["seats"] = seats, ["cities"] = new JsonArray(), ["forces"] = new JsonArray(),
            ["wars"] = new JsonArray(), ["battles"] = new JsonArray(), ["resources"] = new JsonArray(),
            ["activity"] = new JsonArray(), ["peoples"] = new JsonArray(), ["relations"] = new JsonArray(),
            ["accounts"] = new JsonArray(), ["projects"] = new JsonArray()
        };
    }

    private static JsonObject MakeFoggedE0Frame(long turn)
    {
        JsonObject f = MakeValidFrame("e0", turn);
        f["tiles"] = new JsonArray(new JsonArray(0, 0, 1, 0, 0, 0, 0, 0), new JsonArray(1, 0, 1, -1, 4, 0, 0, 0));
        return f;
    }

    private static JsonObject GunzipJson(string b64)
    {
        byte[] gzBytes = Convert.FromBase64String(b64);
        using var ms = new MemoryStream(gzBytes);
        using var gz = new GZipStream(ms, CompressionMode.Decompress);
        using var outMs = new MemoryStream();
        gz.CopyTo(outMs);
        return JsonNode.Parse(ObserverJson.Utf8NoBom.GetString(outMs.ToArray()))!.AsObject();
    }

    private static bool ThrowsInvalidData(Action act)
    {
        try { act(); return false; }
        catch (InvalidDataException) { return true; }
    }

    private static string? FindWatchStaticDir()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            string? cur = start;
            while (!string.IsNullOrEmpty(cur))
            {
                string candidate = Path.Combine(cur, "src", "HumankindArena.WebDashboard", "wwwroot");
                if (File.Exists(Path.Combine(candidate, "index.html"))) return candidate;
                cur = Path.GetDirectoryName(cur);
            }
        }
        return null;
    }
}
