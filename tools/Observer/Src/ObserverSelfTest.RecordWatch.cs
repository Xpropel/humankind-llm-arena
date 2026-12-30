using System.Text.Json.Nodes;

namespace HumankindArena.Observer;

internal static partial class ObserverSelfTest
{
    private static void RunRecordWatchTests(Action<bool, string> check)
    {
        // 1. test_observer.py: recorder separates identity from rank and fame.
        bool idRankOk = true;
        object?[] modes = { false, null, "true", 1, true };
        foreach (object? mode in modes)
        {
            JsonObject world = MakeObserverWorld(300, "loadA");
            JsonObject meta = world["MajorEmpireViews"]![0]!["Meta"]!.AsObject();
            meta["FameLeaderboardEnabled"] = mode switch
            {
                bool b => JsonValue.Create(b),
                int i => JsonValue.Create(i),
                string s => JsonValue.Create(s),
                _ => (JsonNode?)null
            };
            meta["OwnFameRank"] = 0;
            meta["KnownFameStandings"] = new JsonArray(
                new JsonObject { ["EmpireIndex"] = 0, ["IsSelf"] = true, ["EmpireName"] = "Player 0", ["Fame"] = 500, ["FameExact"] = 600, ["Rank"] = 0 },
                new JsonObject { ["EmpireIndex"] = 1, ["IsSelf"] = false, ["EmpireName"] = "Player 1", ["Fame"] = 501, ["FameExact"] = 601, ["Rank"] = 1 });
            var (_, players) = RecordWatchHuman.ReduceFrame(world);
            JsonObject own = players[0]["Meta"]!.AsObject();
            JsonObject foreign = own["KnownFameStandings"]![1]!.AsObject();
            bool isTrueMode = mode is bool mb && mb;
            if (ExportWatchValidators.ReadLong(own["OwnFame"]) != 120 ||
                ObserverJson.GetStrOrNull(foreign, "EmpireName") != "Player 1" ||
                isTrueMode != own.ContainsKey("OwnFameRank") ||
                isTrueMode != foreign.ContainsKey("Fame") ||
                isTrueMode != foreign.ContainsKey("FameExact") ||
                isTrueMode != foreign.ContainsKey("Rank"))
            {
                idRankOk = false;
            }
            meta["KnownFameStandings"]![1]!["IsSelf"] = true;
            if (!ThrowsInvalidData(() => RecordWatchHuman.ReduceFrame(world))) idRankOk = false;
        }
        check(idRankOk, "record_watch separates identity from rank and fame");

        // 2. test_observer.py: native delivery keeps shortage and leech separate.
        var offer = new JsonObject { ["PurchasedCount"] = 7, ["ReceivedCount"] = 4, ["SharedCount"] = 0 };
        bool delivOk = ExportWatchValidators.ReadLong(RecordWatchCore.Received(offer)) == 4;
        var source = new JsonObject { ["Value"] = 7, ["ShortSupply"] = 2, ["LeechedResources"] = 2 };
        offer["ValidAccesses"] = new JsonArray(source.DeepClone());
        offer["FrozenAccesses"] = new JsonArray();
        delivOk &= ExportWatchValidators.ReadLong(RecordWatchCore.Received(offer)) == 3;
        offer["FrozenAccesses"] = new JsonArray(source.DeepClone());
        delivOk &= RecordWatchCore.Received(offer) == null;
        offer["ValidAccesses"] = new JsonArray();
        delivOk &= ExportWatchValidators.ReadLong(RecordWatchCore.Received(offer)) == 0;
        offer["SharedCount"] = 2;
        delivOk &= RecordWatchCore.Received(offer) == null;
        offer["SharedCount"] = 0;
        offer["FrozenAccesses"]![0]!["ShortSupply"] = 0L - 1L;
        delivOk &= RecordWatchCore.Received(offer) == null;
        check(delivOk, "record_watch Received keeps shortage and leech separate");

        // 3. test_observer.py: receipts belong to one seat, never copy trade/source details, idempotent.
        JsonObject rWorld = MakeObserverWorld(300, "load300");
        bool receiptOk = true;
        for (int i = 0; i < 2; i++)
        {
            JsonObject v = rWorld["MajorEmpireViews"]![i]!.AsObject();
            var baseRow = new JsonObject
            {
                ["Name"] = "Strategic02", ["IsDiscovered"] = true, ["TotalAccessCount"] = i + 1,
                ["Receipt"] = new JsonObject { ["Cities"] = 1, ["Outposts"] = 0, ["Foreign"] = i, ["Spy"] = 0, ["Leech"] = 0, ["ThirdPartyId"] = 9 }
            };
            var godRow = (JsonObject)baseRow.DeepClone(); godRow["HaveGodAccess"] = true;
            var undiscRow = (JsonObject)baseRow.DeepClone(); undiscRow["IsDiscovered"] = false;
            v["Economy"]!["Resources"] = new JsonArray(baseRow, godRow, undiscRow);
            v["Diplomacy"] = new JsonObject
            {
                ["MajorRelations"] = new JsonArray(new JsonObject
                {
                    ["OtherEmpireIndex"] = 1 - i,
                    ["ExternalTrade"] = new JsonObject
                    {
                        ["Offers"] = new JsonArray(new JsonObject
                        {
                            ["ResourceName"] = "Strategic02", ["PurchasedCount"] = i + 3,
                            ["ReceivedCount"] = i, ["SharedCount"] = 5, ["MoneyCost"] = 500
                        })
                    }
                })
            };
            JsonObject one = RecordWatchHuman.Human(v, rWorld["Overview"]!.AsObject(), i);
            JsonArray goods = one["Economy"]!["Resources"]!.AsArray();
            string sOne = one.ToJsonString();
            if (goods.Count != 1 ||
                ExportWatchValidators.ReadLong(goods[0]!["Receipt"]!["Foreign"]) != i ||
                ExportWatchValidators.ReadLong(goods[0]!["ObservedLicenses"]) != i + 3 ||
                ExportWatchValidators.ReadLong(goods[0]!["ObservedDelivery"]) != i ||
                ExportWatchValidators.ReadLong(goods[0]!["ObservedShared"]) != 5 ||
                sOne.Contains("ThirdPartyId", StringComparison.Ordinal) ||
                sOne.Contains("ExternalTrade", StringComparison.Ordinal))
            {
                receiptOk = false;
            }
            JsonObject again = RecordWatchHuman.Human(one, rWorld["Overview"]!.AsObject(), i);
            if (!RecordWatchCore.SameJson(again["Economy"]!["Resources"], goods)) receiptOk = false;
            one["Economy"]!["Resources"]![0]!["ObservedDelivery"] = 300;
            JsonObject retried = RecordWatchHuman.Human(one, rWorld["Overview"]!.AsObject(), i);
            if (retried["Economy"]!["Resources"]![0]!.AsObject().ContainsKey("ObservedDelivery")) receiptOk = false;
        }
        check(receiptOk, "record_watch receipts stay single-seat and idempotent");

        // 4. test_observer.py: unappeared resources dropped for defense in depth.
        JsonObject uWorld = MakeObserverWorld(300, "load300");
        JsonObject v0 = uWorld["MajorEmpireViews"]![0]!.AsObject();
        v0["Meta"]!["BridgeVersion"] = "0.6.20";
        v0["Meta"]!["WorldSeed"] = null;
        var goodRes = new JsonObject
        {
            ["Name"] = "Strategic02", ["IsDiscovered"] = true, ["HasAppeared"] = true, ["TotalAccessCount"] = 2,
            ["Receipt"] = new JsonObject { ["Cities"] = 1, ["Outposts"] = 1, ["Foreign"] = 0, ["Spy"] = 0, ["Leech"] = 0 }
        };
        var unap = (JsonObject)goodRes.DeepClone(); unap["Name"] = "Strategic05"; unap["HasAppeared"] = false;
        var omit = (JsonObject)goodRes.DeepClone(); omit["Name"] = "Strategic06"; omit.Remove("HasAppeared");
        v0["Economy"]!["Resources"] = new JsonArray(goodRes, unap, omit);
        JsonObject proj = RecordWatchHuman.Human(v0, uWorld["Overview"]!.AsObject(), 0);
        JsonArray pRes = proj["Economy"]!["Resources"]!.AsArray();
        JsonObject v1 = uWorld["MajorEmpireViews"]![1]!.AsObject();
        var legUnap = (JsonObject)goodRes.DeepClone(); legUnap["Name"] = "Strategic03"; legUnap["HasAppeared"] = false;
        v1["Economy"]!["Resources"] = new JsonArray(legUnap);
        check(pRes.Count == 1 && ObserverJson.GetStrOrNull(pRes[0]!.AsObject(), "Name") == "Strategic02" &&
              ObserverJson.GetBoolOrFalse(pRes[0]!.AsObject(), "HasAppeared") &&
              RecordWatchHuman.Human(v1, uWorld["Overview"]!.AsObject(), 1)["Economy"]!["Resources"]!.AsArray().Count == 0,
            "record_watch drops unappeared resources across 0.6.20 and legacy 0.6.16");

        // 5. test_observer.py: siege & battle FoW isolation + trade theft count.
        var rawSiege = new JsonObject
        {
            ["BattleGuid"] = 33, ["TileIndex"] = 99, ["ViewerRole"] = "Besieger", ["IsVisibleToViewer"] = true,
            ["BesiegerEmpireIndex"] = 1, ["DefenderEmpireIndex"] = 0, ["CanLaunchAssault"] = true, ["CanLaunchSortie"] = true,
            ["SiegeWorksStock"] = 10, ["SettlementGuid"] = 112
        };
        JsonObject sDef = RecordWatchCore.Siege(rawSiege, 0);
        var rawThird = (JsonObject)rawSiege.DeepClone(); rawThird["ViewerRole"] = "ThirdPartyVisible";
        JsonObject sThird = RecordWatchCore.Siege(rawThird, 2);
        var theftsArmy = new JsonObject
        {
            ["ActiveTradeThefts"] = new JsonArray(
                new JsonObject { ["StealerEmpireIndex"] = 0, ["TileIndex"] = 12, ["AllocationVerified"] = true, ["IsStealing"] = true },
                new JsonObject { ["StealerEmpireIndex"] = 1, ["TileIndex"] = 13, ["AllocationVerified"] = true, ["IsStealing"] = true })
        };
        check(sDef.Count == 2 && ExportWatchValidators.ReadLong(sThird["BattleGuid"]) == 0 &&
              !sThird.ContainsKey("SettlementGuid") && RecordWatchCore.OwnActiveTradeTheftCount(theftsArmy, 0) == 1,
            "record_watch siege isolation, ThirdPartyVisible guid=0, and trade theft count");

        // 6. test_r28_observer_hardening.py: Library.Link malformed/blank/null-turn + atomic publish + symlink refusal.
        string tmp = Path.Combine(Path.GetTempPath(), "obs_rw_st_" + Guid.NewGuid().ToString("N"));
        try
        {
            string runDir = Path.Combine(tmp, "run");
            Directory.CreateDirectory(runDir);
            JsonObject lWorld = MakeObserverWorld(300, "demo");
            JsonObject ov = lWorld["Overview"]!.AsObject();
            File.WriteAllBytes(Path.Combine(runDir, "match_manifest.json"), RecordWatchLibrary.Encode(new JsonObject
            {
                ["NumberOfMajorEmpires"] = ov["NumberOfMajorEmpires"]!.DeepClone(),
                ["GameId"] = ov["GameId"]!.DeepClone(),
                ["LoadId"] = ov["LoadId"]!.DeepClone(),
                ["RedactedConfig"] = new JsonObject
                {
                    ["PlayerSeats"] = new JsonArray(1),
                    ["DefaultModelProfile"] = new JsonObject { ["Model"] = "m" }
                }
            }));
            var publishedNames = new List<string>();
            var lib = new RecordWatchLibrary.Library(Path.Combine(tmp, "out"), "demo", 64, runDir, (p, data) =>
            {
                publishedNames.Add(Path.GetFileName(p));
                RecordWatchLibrary.Publish(p, data);
            }) { Quiet = true };
            bool added = lib.Add(lWorld);
            string toolLines = string.Join("\n", new[]
            {
                "",
                "   ",
                "{malformed json",
                "[1,2,3]",
                "{\"EmpireIndex\":1,\"Round\":1,\"Turn\":null,\"ToolName\":\"city_queue\",\"Succeeded\":true}",
                "{\"EmpireIndex\":1,\"Round\":1,\"Turn\":300,\"ToolName\":\"city_queue\",\"Succeeded\":true}"
            }) + "\n";
            File.WriteAllText(Path.Combine(runDir, "tool_calls.jsonl"), toolLines, ObserverJson.Utf8NoBom);
            lib.Link(save: true);
            string[] written = File.ReadAllLines(Path.Combine(lib.Root, "tool_calls.jsonl"), ObserverJson.Utf8NoBom);
            bool linkOk = added && publishedNames.Contains("tool_calls.jsonl") && written.Length == 1 &&
                          ObserverJson.GetStrOrNull(JsonNode.Parse(written[0])!.AsObject(), "ToolName") == "city_queue" &&
                          ExportWatchValidators.ReadLong(lib.Manifest!["SkippedMalformedToolLogLines"]) == 2;
            check(linkOk, "record_watch R28 Library.Link skips malformed/null-turn and publishes atomically");

            string srcDir = Path.Combine(tmp, "sym_src");
            Directory.CreateDirectory(srcDir);
            var lib2 = new RecordWatchLibrary.Library(Path.Combine(tmp, "out2"), "demo", 64) { Quiet = true };
            bool symRejected = ThrowsInvalidData(() => RecordWatchLibrary.Convert(lib2, srcDir, p => p == srcDir));
            check(symRejected, "record_watch R28 Convert rejects symlinked source directory");

            // SR23: reject bidi title, trailing-\n BridgeVersion redaction bypass, non-array UnavailableSections, float/bool BattleGuid, and handle JSONL BOM.
            bool bidiRejected = ThrowsInvalidData(() => new RecordWatchLibrary.Library(Path.Combine(tmp, "out_bidi"), "ok\u202Ebad", 64));
            JsonObject nlWorld = MakeObserverWorld(300, "demo");
            nlWorld["MajorEmpireViews"]![0]!["Meta"]!["BridgeVersion"] = "0.6.16\n";
            bool verNlRejected = ThrowsInvalidData(() => RecordWatchHuman.ReduceFrame(nlWorld));
            JsonObject badUnavWorld = MakeObserverWorld(300, "demo");
            badUnavWorld["MajorEmpireViews"]![0]!["UnavailableSections"] = "Military";
            bool unavStrRejected = ThrowsInvalidData(() => RecordWatchHuman.ReduceFrame(badUnavWorld));
            var floatPin = new JsonObject { ["BattleGuid"] = 0.0, ["BattleTileIndex"] = 0, ["BattleColumn"] = 0, ["BattleRow"] = 0, ["BattleUnits"] = new JsonArray() };
            var boolPin = new JsonObject { ["BattleGuid"] = false, ["BattleTileIndex"] = 0, ["BattleColumn"] = 0, ["BattleRow"] = 0, ["BattleUnits"] = new JsonArray() };
            bool pinRejected = RecordWatchCore.Battle(floatPin, 2).Count == 0 && RecordWatchCore.Battle(boolPin, 2).Count == 0;
            File.WriteAllBytes(Path.Combine(runDir, "tool_calls.jsonl"),
                new byte[] { 0xEF, 0xBB, 0xBF }.Concat(ObserverJson.Utf8NoBom.GetBytes("{\"EmpireIndex\":1,\"Round\":1,\"Turn\":300,\"ToolName\":\"city_queue\",\"Succeeded\":true}\n")).ToArray());
            var libBom = new RecordWatchLibrary.Library(Path.Combine(tmp, "out_bom"), "demo", 64, runDir) { Quiet = true };
            libBom.Add(lWorld);
            libBom.Link(save: true);
            string[] bomWritten = File.ReadAllLines(Path.Combine(libBom.Root, "tool_calls.jsonl"), ObserverJson.Utf8NoBom);
            check(bidiRejected && verNlRejected && unavStrRejected && pinRejected && bomWritten.Length == 1,
                "record_watch SR23 rejects bidi/nl-version/non-array-unav/float-bool-pin and strips JSONL BOM");
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    private static JsonObject MakeObserverWorld(long turn, string load)
    {
        var meta = new JsonObject
        {
            ["GameId"] = "same", ["LoadId"] = load, ["Turn"] = turn, ["SandboxFrame"] = 14,
            ["CapturedAtUtc"] = "2026-09-10T00:01:02Z", ["WorldWidth"] = 2, ["WorldHeight"] = 1,
            ["WorldWrap"] = false, ["NumberOfMajorEmpires"] = 2
        };
        var game = (JsonObject)meta.DeepClone();
        game["IsInGame"] = true;
        game["MajorEmpires"] = new JsonArray(new JsonObject { ["EmpireIndex"] = 0 }, new JsonObject { ["EmpireIndex"] = 1 });
        var cells = new JsonArray();
        for (int i = 0; i < 2; i++)
        {
            cells.Add(new JsonObject
            {
                ["TileIndex"] = i, ["Column"] = i, ["Row"] = 0, ["TerrainType"] = "Prairie",
                ["VisibilityState"] = "GodOmniscient", ["DistrictName"] = "Industry",
                ["ResourceDepositName"] = "Iron", ["VisibleArmyGuid"] = 102
            });
        }
        var players = new JsonArray();
        for (int i = 0; i < 2; i++)
        {
            var pm = (JsonObject)meta.DeepClone();
            pm["EmpireIndex"] = i;
            pm["WorldSeed"] = 0;
            pm["OwnFame"] = 120 + i;
            pm["BridgeVersion"] = "0.6.16";
            var pTiles = new JsonArray();
            for (int j = 0; j < 2; j++)
            {
                var c = (JsonObject)cells[j]!.DeepClone();
                c["VisibilityState"] = j == i ? "LiveVisible" : "ExploredFogged";
                pTiles.Add(c);
            }
            players.Add(new JsonObject
            {
                ["Meta"] = pm,
                ["Map"] = new JsonObject { ["HexTilesIncluded"] = true, ["ExploredHexTiles"] = pTiles },
                ["Economy"] = new JsonObject { ["MoneyStockExact"] = i == 0 ? JsonValue.Create(-7.875) : JsonValue.Create(0), ["ResearchNet"] = 2.5 },
                ["EraAndCulture"] = new JsonObject { ["CurrentEraIndex"] = 2, ["CurrentFactionName"] = "Civilization_Era2_Test" },
                ["MemoryScratchpad"] = "private diary"
            });
        }
        return new JsonObject { ["Overview"] = game, ["AllGodHexTiles"] = cells, ["MajorEmpireViews"] = players };
    }
}
