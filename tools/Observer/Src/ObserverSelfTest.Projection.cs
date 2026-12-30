using System.Text.Json.Nodes;

namespace HumankindArena.Observer;

internal static partial class ObserverSelfTest
{
    private static void RunProjectionTests(Action<bool, string> check)
    {
        // 1. test_projection.py: require_explicit_seed_redaction on 0.6.17+.
        bool seedOk = true;
        object?[] seedCases = { null, 0, 1, false, "0", "absent" };
        foreach (object? val in seedCases)
        {
            JsonObject w = MakeProjectionWorld(30, legacy: false);
            w["Overview"]!["WorldSeed"] = 123456789;
            JsonObject v0Meta = w["MajorEmpireViews"]![0]!["Meta"]!.AsObject();
            if (val is string sv && sv == "absent")
            {
                v0Meta.Remove("WorldSeed");
                v0Meta.Remove("BridgeVersion");
            }
            else
            {
                v0Meta["WorldSeed"] = val switch
                {
                    int i => JsonValue.Create(i),
                    bool b => JsonValue.Create(b),
                    string s => JsonValue.Create(s),
                    _ => (JsonNode?)null
                };
            }
            if (val == null)
            {
                var (game, _) = RecordWatchHuman.ReduceFrame(w);
                if (game["Overview"]!.AsObject().ContainsKey("WorldSeed")) seedOk = false;
            }
            else if (!ThrowsInvalidData(() => RecordWatchHuman.ReduceFrame(w)))
            {
                seedOk = false;
            }
        }
        check(seedOk, "test_projection requires explicit WorldSeed null redaction on 0.6.17+");

        // 2. test_projection.py: project progress scoped, preserves 0 and native timer, strips secrets.
        var (_, pPlayers) = RecordWatchHuman.ReduceFrame(MakeProjectionWorld(30, legacy: false));
        JsonArray ewcs = pPlayers[1]["WondersAndProjects"]!["EmpireWideConstructions"]!.AsArray();
        string[] names = ewcs.Select(e => ObserverJson.GetStrOrNull(e!.AsObject(), "DefinitionName") ?? string.Empty).ToArray();
        string ewcStr = ewcs.ToJsonString();
        JsonObject frozenRow = ewcs.OfType<JsonObject>().First(e => ObserverJson.GetStrOrNull(e, "DefinitionName") == "FrozenBuild");
        JsonObject stalledRow = ewcs.OfType<JsonObject>().First(e => ObserverJson.GetStrOrNull(e, "DefinitionName") == "StalledBuild");
        check(names.SequenceEqual(new[] { "ObservedBuild", "FrozenBuild", "StalledBuild", "ZeroBuild" }) &&
              !ewcStr.Contains("ProjectReference", StringComparison.Ordinal) &&
              !ewcStr.Contains("PoolAllocationIndex", StringComparison.Ordinal) &&
              !ewcStr.Contains("ForeignWork", StringComparison.Ordinal) &&
              !ewcStr.Contains("ForeignSite", StringComparison.Ordinal) &&
              ExportWatchValidators.ReadLong(frozenRow["RawProductionTimer"]) == (0L - 2L) &&
              ExportWatchValidators.ReadLong(stalledRow["RawProductionTimer"]) == int.MaxValue,
            "test_projection scopes EWC progress and preserves zero/negative/int.MaxValue timers");

        // 3. test_projection.py: public battle marker validation (BattleGuid=0).
        long noneSeat = 0L - 1L;
        var pubMarker = new JsonObject
        {
            ["BattleGuid"] = 0L, ["ViewerBattleSlot"] = 0, ["BattleState"] = "ContenderRound", ["IsFinished"] = false,
            ["AttackerEmpireIndex"] = noneSeat, ["DefenderEmpireIndex"] = noneSeat, ["EmpirePlayingIndex"] = noneSeat,
            ["BattleTileIndex"] = 1, ["BattleColumn"] = 1, ["BattleRow"] = 0, ["BattleUnits"] = new JsonArray()
        };
        JsonObject pubOut = RecordWatchCore.Battle(pubMarker, 2);
        var badPubReport = (JsonObject)pubMarker.DeepClone();
        badPubReport["Report"] = new JsonObject { ["Units"] = new JsonArray() };
        var badPubAttacker = (JsonObject)pubMarker.DeepClone();
        badPubAttacker["AttackerEmpireIndex"] = 0;
        check(pubOut.Count > 0 && RecordWatchCore.Battle(badPubReport, 2).Count == 0 && RecordWatchCore.Battle(badPubAttacker, 2).Count == 0,
            "test_projection accepts valid public battle pin and rejects tainted pins");

        // 4. test_projection.py: role, FoW, UInt64 IDs, private rows, and ReduceFrame idempotency.
        JsonObject w30 = MakeProjectionWorld(30, legacy: false);
        var (proj, players30) = RecordWatchHuman.ReduceFrame(w30);
        var (projAgain, _) = RecordWatchHuman.ReduceFrame(proj);
        JsonObject rel0 = players30[0]["Diplomacy"]!["MajorRelations"]![0]!.AsObject();
        JsonObject surr0 = players30[0]["Diplomacy"]!["SurrenderPropositions"]![0]!.AsObject();
        JsonObject w31 = MakeProjectionWorld(31, legacy: false);
        var (_, players31) = RecordWatchHuman.ReduceFrame(w31);
        JsonObject repUnit = players31[0]["Military"]!["ActiveBattles"]![0]!["Report"]!["Units"]![0]!.AsObject();
        JsonObject metrics0 = ChroniclePort.Metric(players30[0]);
        var p4Fails = new List<string>();
        if (!RecordWatchCore.SameJson(proj, projAgain)) p4Fails.Add("idempotency");
        if (rel0.ContainsKey("TheirWarSupport")) p4Fails.Add("TheirWarSupport");
        if (!rel0.ContainsKey("MyCurrentWarScoreExact")) p4Fails.Add("MyCurrentWarScoreExact");
        if (surr0["IsForced"] != null || surr0["ProposedAtTurn"] != null) p4Fails.Add("surrender");
        if (ExportWatchValidators.ReadLong(repUnit["ArmyGuid"]) != 1) p4Fails.Add("ArmyGuid");
        if (ExportWatchValidators.ReadLong(metrics0["Captured"]) != 3000000) p4Fails.Add("Captured");
        if (metrics0["Armies"] != null || metrics0["Demands"] != null) p4Fails.Add("metricsNull");
        check(p4Fails.Count == 0,
            "test_projection UInt64/FoW/surrender/handle-mask/idempotency/chronicle metrics" +
            (p4Fails.Count == 0 ? string.Empty : " [" + string.Join(",", p4Fails) + "]"));

        // 5. test_projection.py: ExportWatchValidators rejects fogged overlay and unrelated siege defender.
        JsonObject fogFrame = MakeFoggedE0Frame(31);
        fogFrame["cities"]!.AsArray().Add(new JsonObject { ["at"] = 1, ["seat"] = 0 });
        bool fogCityRejected = ThrowsInvalidData(() => ExportWatchValidators.Validate(fogFrame, MakePoint(31, null), "e0", 2));
        JsonObject siegeFrame = MakeValidFrame("e0", 30);
        siegeFrame["battles"]!.AsArray().Add(new JsonObject
        {
            ["at"] = 0, ["a"] = 0, ["b"] = 1, ["playing"] = 0, ["state"] = "Siege", ["participant"] = true,
            ["arena"] = new JsonArray(), ["points"] = new JsonArray(), ["walls"] = new JsonArray(), ["units"] = new JsonArray(),
            ["sides"] = new JsonArray(new JsonObject { ["seat"] = 0, ["siege"] = new JsonObject { ["besieger"] = 0, ["defender"] = 2 } })
        });
        bool badSiegeRejected = ThrowsInvalidData(() => ExportWatchValidators.Validate(siegeFrame, MakePoint(30, null), "e0", 2));
        check(fogCityRejected && badSiegeRejected, "test_projection export_watch rejects fogged city and unrelated siege");

        // 6. SR23: ObserverJson.IsNumberExact & ReconcilePort float64/int64/1e30/mixed-key/exponent parity.
        var (_, eqFloatDiff) = ReconcilePort.Changes(JsonNode.Parse("{\"x\":1.0000000000000001}"), JsonNode.Parse("{\"x\":1.0}"));
        var (_, bigFloatDiff) = ReconcilePort.Changes(JsonNode.Parse("{\"x\":1e30}"), JsonNode.Parse("{\"x\":1.00000000001e30}"));
        var (_, bigIntDiff) = ReconcilePort.Changes(JsonNode.Parse("{\"x\":9007199254740992}"), JsonNode.Parse("{\"x\":9007199254740993}"));
        bool mixedRejected = ThrowsInvalidData(() => ReconcilePort.VerifyNativeScoreboardOrder(
            JsonNode.Parse("[{\"seat\":0,\"fame\":10,\"EmpireIndex\":0}]")!.AsArray()));
        bool hugeRejected = ThrowsInvalidData(() => ReconcilePort.VerifyNativeScoreboardOrder(
            JsonNode.Parse("[{\"seat\":0,\"fame\":1e30}]")!.AsArray()));
        bool expStrOk = ReconcilePort.VerifyNativeScoreboardOrder(
            JsonNode.Parse("[{\"seat\":1,\"fame\":\"1_000\"},{\"seat\":0,\"fame\":\"1e2\"}]")!.AsArray());
        bool badStrRejected = ThrowsInvalidData(() => ReconcilePort.VerifyNativeScoreboardOrder(
            JsonNode.Parse("[{\"seat\":0,\"fame\":\"1__000\"}]")!.AsArray()));
        bool hugeTruthy = ObserverJson.IsNumber(JsonNode.Parse("1e30"), out decimal hugeDec, out _) && hugeDec != 0m;
        check(eqFloatDiff.Count == 0 && bigFloatDiff.Count == 1 && bigIntDiff.Count == 1 &&
              mixedRejected && hugeRejected && expStrOk && badStrRejected && hugeTruthy,
            "reconcile SR23 float64/int64 diff, mixed-key/1e30 rejection, 1e2/1_000 strings, non-zero overflow");

        // 7. SR24: ChroniclePort.Identity rejects missing and non-array Failures.
        string hex64A = new string('a', 64);
        string hex64B = new string('b', 64);
        var validChronRec = new JsonObject
        {
            ["Schema"] = 2, ["ConditionsMet"] = true, ["Failures"] = new JsonArray(),
            ["GameId"] = "g", ["LoadId"] = "l", ["Turn"] = 1,
            ["FingerprintVersion"] = 5, ["Fingerprint"] = hex64A,
            ["Plan"] = new JsonObject { ["SourceTurn"] = 1, ["TargetTurn"] = 1, ["SeatCount"] = 2, ["SourceSha256"] = hex64B }
        };
        var missingFailuresRec = (JsonObject)validChronRec.DeepClone();
        missingFailuresRec.Remove("Failures");
        var nonArrayFailuresRec = (JsonObject)validChronRec.DeepClone();
        nonArrayFailuresRec["Failures"] = "none";
        check(ChroniclePort.Identity(validChronRec)["NumberOfMajorEmpires"] != null &&
              ThrowsInvalidData(() => ChroniclePort.Identity(missingFailuresRec)) &&
              ThrowsInvalidData(() => ChroniclePort.Identity(nonArrayFailuresRec)),
            "chronicle SR24 Identity rejects missing and non-array Failures");
    }

    private static JsonObject MakeProjectionWorld(long turn, bool legacy)
    {
        ulong high = (1UL << 63) + 13UL;
        var header = new JsonObject
        {
            ["GameId"] = "display", ["LoadId"] = "one", ["Turn"] = turn, ["SandboxFrame"] = 7,
            ["CapturedAtUtc"] = "2026-09-10T00:01:02Z", ["WorldWidth"] = 4, ["WorldHeight"] = 1,
            ["WorldWrap"] = false, ["NumberOfMajorEmpires"] = 3
        };
        var seats = new JsonArray(
            new JsonObject { ["EmpireIndex"] = 0, ["MoneyStock"] = 0 },
            new JsonObject { ["EmpireIndex"] = 1, ["MoneyStock"] = 0 },
            new JsonObject { ["EmpireIndex"] = 2, ["MoneyStock"] = 0 });
        var grid = new JsonArray();
        for (int i = 0; i < 4; i++)
        {
            grid.Add(new JsonObject
            {
                ["TileIndex"] = i, ["Column"] = i, ["Row"] = 0, ["VisibilityState"] = "GodOmniscient",
                ["TerrainType"] = "Prairie", ["DistrictName"] = i == 2 ? "HiddenFoundry" : "",
                ["VisibleArmyGuid"] = high
            });
        }
        var game = (JsonObject)header.DeepClone();
        game["MajorEmpires"] = seats;
        game["IsInGame"] = true;
        string phase = turn == 30 ? "Siege" : "ContenderRound";
        var unit = new JsonObject
        {
            ["TileIndex"] = 1, ["Column"] = 1, ["Row"] = 0, ["EmpireIndex"] = 0, ["IsVisibleToViewer"] = true,
            ["IsDead"] = false, ["IsUndeployed"] = false, ["State"] = "Deployed", ["BattleUnitState"] = "Deployed",
            ["DefinitionName"] = "Archer", ["HealthRatio"] = 0.5, ["CombatHealthRatio"] = 0.5,
            ["BattleSightOnly"] = false, ["ArmyGuid"] = high
        };
        var baseBattle = new JsonObject
        {
            ["BattleTileIndex"] = 1, ["BattleGuid"] = high, ["IsFinished"] = false, ["BattleType"] = "Siege",
            ["AttackerEmpireIndex"] = 0, ["DefenderEmpireIndex"] = 1, ["CurrentRound"] = 0, ["BattleState"] = phase,
            ["BattleUnits"] = turn == 31 ? new JsonArray(unit.DeepClone()) : new JsonArray()
        };
        var views = new JsonArray();
        for (int i = 0; i < 3; i++)
        {
            var vm = (JsonObject)header.DeepClone();
            vm["EmpireIndex"] = i;
            vm["BridgeVersion"] = legacy ? "0.6.16" : "0.6.17";
            vm["WorldSeed"] = legacy ? JsonValue.Create(0) : (JsonNode?)null;
            vm["OwnFame"] = i == 0 ? 0 : 71000 + i;
            vm["OwnFameRank"] = i;
            if (!legacy && i != 2) vm["FameLeaderboardEnabled"] = i == 1;
            var kfs = new JsonArray();
            for (int j = 0; j < 3; j++)
            {
                kfs.Add(new JsonObject
                {
                    ["EmpireIndex"] = j, ["IsSelf"] = j == i, ["EraIndex"] = 2 + j,
                    ["Fame"] = 70000 + j, ["FameExact"] = 88000 + j, ["Rank"] = j
                });
            }
            vm["KnownFameStandings"] = kfs;
            var explored = new JsonArray();
            for (int k = 0; k < 3; k++)
            {
                var c = (JsonObject)grid[k]!.DeepClone();
                c["VisibilityState"] = k == 2 ? "ExploredFogged" : "LiveVisible";
                explored.Add(c);
            }
            var v = new JsonObject
            {
                ["Meta"] = vm,
                ["Map"] = new JsonObject { ["HexTilesIncluded"] = true, ["ExploredHexTiles"] = explored },
                ["Economy"] = new JsonObject
                {
                    ["MoneyStock"] = i == 0 ? (JsonNode?)null : JsonValue.Create(0),
                    ["MoneyNet"] = 0L - 1L,
                    ["CityCounts"] = new JsonObject { ["CapturedCityCount"] = 3000000, ["OccupiedCityCount"] = 0 }
                },
                ["EraAndCulture"] = new JsonObject(),
                ["Technology"] = new JsonObject
                {
                    ["Queue"] = new JsonArray(new JsonObject { ["QueueIndex"] = 0, ["DefinitionName"] = "Research", ["Cost"] = 0, ["InvestedScience"] = 0, ["TurnsRemainingEstimate"] = 2500000 })
                },
                ["Settlements"] = i == 1
                    ? new JsonArray(new JsonObject { ["TileIndex"] = 0, ["Column"] = 0, ["Row"] = 0, ["Name"] = "Capital", ["Status"] = "City", ["ConstructionQueue"] = new JsonArray() })
                    : new JsonArray()
            };
            if (i == 1)
            {
                var obs = new JsonObject
                {
                    ["EmpireIndex"] = 1, ["Status"] = "InConstruction", ["DefinitionName"] = "ObservedBuild", ["IsAllocated"] = true,
                    ["TileIndex"] = 0, ["CostExact"] = 11200, ["InvestedExact"] = 7336.25, ["ProductionGainPerTurnExact"] = 494.42,
                    ["RawProductionTimer"] = 8, ["ProjectReference"] = "secret", ["NumberOfRemainingProductionTurns"] = 8, ["PoolAllocationIndex"] = 111
                };
                var frz = (JsonObject)obs.DeepClone(); frz["DefinitionName"] = "FrozenBuild"; frz["Status"] = "Freezed"; frz["IsFrozen"] = true; frz["ProductionGainPerTurnExact"] = 0; frz["RawProductionTimer"] = 0L - 2L;
                var stl = (JsonObject)obs.DeepClone(); stl["DefinitionName"] = "StalledBuild"; stl["RawProductionTimer"] = int.MaxValue;
                var zro = (JsonObject)obs.DeepClone(); zro["DefinitionName"] = "ZeroBuild"; zro["RawProductionTimer"] = 0;
                var fwk = (JsonObject)obs.DeepClone(); fwk["DefinitionName"] = "ForeignWork"; fwk["EmpireIndex"] = 0;
                var fst = (JsonObject)obs.DeepClone(); fst["DefinitionName"] = "ForeignSite"; fst["VisibleSiteOnly"] = true;
                v["WondersAndProjects"] = new JsonObject { ["EmpireWideConstructions"] = new JsonArray(obs, frz, stl, zro, fwk, fst) };
            }
            var rels = i < 2
                ? new JsonArray(new JsonObject
                {
                    ["OtherEmpireIndex"] = 1 - i, ["IsAtWar"] = true, ["WarSupportMaximum"] = 2500010 + i, ["MyWarSupport"] = i,
                    ["TheirWarSupportKnown"] = false, ["TheirWarSupport"] = 432, ["WarScoreStatus"] = "Direct",
                    ["MyCurrentWarScoreExact"] = 0L - 1L, ["TheirCurrentWarScoreExact"] = 0
                })
                : new JsonArray();
            v["Diplomacy"] = new JsonObject
            {
                ["MajorRelations"] = rels,
                ["SurrenderPropositions"] = new JsonArray(new JsonObject
                {
                    ["WinnerEmpireIndex"] = 0, ["LoserEmpireIndex"] = 1, ["Status"] = "None",
                    ["EmpireToFill"] = 0, ["IsForced"] = true, ["ProposedAtTurn"] = 28
                })
            };
            var bCopy = (JsonObject)baseBattle.DeepClone();
            bCopy["ViewerBattleSlot"] = 0;
            if (i < 2)
            {
                bCopy["ViewerTurn"] = new JsonObject { ["EmpireIndex"] = i, ["BattleState"] = phase, ["ViewerRole"] = i == 0 ? "Attacker" : "Defender" };
                if (turn == 31 && i == 0)
                    bCopy["Report"] = new JsonObject { ["Available"] = true, ["SimulationBattleState"] = phase, ["Units"] = new JsonArray(unit.DeepClone()) };
            }
            v["Military"] = new JsonObject { ["ActiveBattles"] = new JsonArray(bCopy), ["ActiveSieges"] = new JsonArray() };
            views.Add(v);
        }
        return new JsonObject { ["Overview"] = game, ["AllGodHexTiles"] = grid, ["AllActiveBattles"] = new JsonArray(baseBattle), ["MajorEmpireViews"] = views };
    }
}
