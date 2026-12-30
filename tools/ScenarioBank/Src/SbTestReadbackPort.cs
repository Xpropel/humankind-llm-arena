using System.IO.Compression;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_readback.py exercising ReadbackPort and AuditPort.
/// Part 1 covers fixtures, project cost/timer masking, legacy occupied-city rejection,
/// control counters/centers, and peace editor/submission rules.
/// </summary>
public static partial class SbTestReadbackPort
{
    private const int NegOne = 0 - 1;

    public static int RunSelfTest(string repoRoot)
    {
        string release = BankPort.ReadReleaseVersion(Path.GetFullPath(repoRoot));
        int passed = 0;

        TestSharedCostRequiresThisSeatAndExactData(release); passed++;
        TestLegacyHiddenCenterMetadataDisqualifiesInput(); passed++;
        TestControlUsesItsFrameNotCapUsageOrRosterLengths(release); passed++;
        TestControlCentersRequireLiveTilesAndMatchingPublicTerritories(release); passed++;
        TestPeaceNeverUsesRetainedSubmissionFieldsOnPrivateEditor(release); passed++;
        TestPeaceSubmittedTurnAndDirectionFollowVisibleOffer(release); passed++;
        TestPeaceRejectsAbsentHiddenAmbiguousAndCrossSeatTargets(release); passed++;
        TestNewQuestionPlansBindPanelsAndExcludeAnswers(release); passed++;
        TestWarTurnBelongsToExactQuestionRevision(release); passed++;
        TestPhaseTransitionCountsPrincipalsOnly(release); passed++;
        TestKnownSupportDoesNotExposeObserverValues(release); passed++;
        TestTradeCountsAndCompletedAlternatives(release); passed++;
        TestProtocolPinsNumericIndicesAndSeparateProduction(release); passed++;
        TestOpaqueOutputAndMismatchedFrames(release); passed++;

        Console.WriteLine($"SbTestReadbackPort self-test: {passed}/14 passed");
        return 0;
    }

    internal static JsonObject Seat()
    {
        var deposits = new JsonArray(new JsonObject
        {
            ["Name"] = "Ore",
            ["IsDiscovered"] = true,
            ["HasAppeared"] = true,
            ["TotalAccessCount"] = 17,
            ["TotalAccessCountExact"] = 17,
            ["ExtractedInOwnTerritories"] = 2,
            ["HaveGodAccess"] = false
        });
        var offer = new JsonObject
        {
            ["ResourceName"] = "Ore",
            ["PurchasedCount"] = 14,
            ["SharedCount"] = 0,
            ["ValidAccesses"] = new JsonArray(new JsonObject { ["Value"] = 14, ["LeechedResources"] = 2, ["ShortSupply"] = 1 }),
            ["FrozenAccesses"] = new JsonArray()
        };
        var relations = new JsonArray(
            new JsonObject
            {
                ["OtherEmpireIndex"] = 0,
                ["IsAtWar"] = true,
                ["MyWarSupport"] = 0,
                ["TheirWarSupport"] = 98,
                ["TheirWarSupportKnown"] = true,
                ["ExternalTrade"] = new JsonObject { ["Offers"] = new JsonArray(offer) }
            },
            new JsonObject
            {
                ["OtherEmpireIndex"] = 2,
                ["IsAtWar"] = true,
                ["MyWarSupport"] = 4,
                ["TheirWarSupport"] = 92,
                ["TheirWarSupportKnown"] = false
            });
        return new JsonObject
        {
            ["Meta"] = new JsonObject
            {
                ["EmpireIndex"] = 1,
                ["Turn"] = 252,
                ["NumberOfMajorEmpires"] = 4,
                ["IsAlive"] = true,
                ["GameId"] = "test",
                ["LoadId"] = "only",
                ["WorldSeed"] = null,
                ["SandboxFrame"] = 79,
                ["BridgeVersion"] = "0.6.17",
                ["OwnFame"] = 35
            },
            ["UnavailableSections"] = new JsonArray(),
            ["EraAndCulture"] = new JsonObject { ["CurrentEraIndex"] = 6 },
            ["Map"] = new JsonObject { ["HexTilesIncluded"] = true, ["ExploredHexTiles"] = new JsonArray() },
            ["Military"] = new JsonObject
            {
                ["ActiveBattles"] = new JsonArray(new JsonObject { ["ViewerTurn"] = null, ["IsFinished"] = false }),
                ["OwnArmies"] = new JsonArray(),
                ["OwnSquadrons"] = new JsonArray()
            },
            ["Diplomacy"] = new JsonObject { ["NumberOfWars"] = 2, ["MajorRelations"] = relations },
            ["Economy"] = new JsonObject { ["CityCountingTowardCap"] = 4, ["CityCap"] = 5, ["Resources"] = deposits },
            ["Technology"] = new JsonObject
            {
                ["AllTechnologies"] = new JsonArray(
                    new JsonObject
                    {
                        ["DefinitionName"] = "Technology_A",
                        ["State"] = "Available",
                        ["IsInQueue"] = false,
                        ["Prerequisites"] = new JsonArray("Technology_B", "Technology_C"),
                        ["PrerequisiteSatisfied"] = true
                    },
                    new JsonObject { ["DefinitionName"] = "Technology_B", ["State"] = "Completed" },
                    new JsonObject { ["DefinitionName"] = "Technology_C", ["State"] = "Available" })
            }
        };
    }

    internal static JsonObject Negotiation()
    {
        var v = Seat();
        var meta = v["Meta"]!.AsObject();
        meta["EliminationCountdown"] = 4;
        meta["WorldWidth"] = 10;
        meta["WorldHeight"] = 6;
        meta["KnownFameStandings"] = new JsonArray(
            new JsonObject { ["EmpireIndex"] = 0, ["IsSelf"] = false },
            new JsonObject { ["EmpireIndex"] = 1, ["IsSelf"] = true },
            new JsonObject { ["EmpireIndex"] = 2, ["IsSelf"] = false });
        v["Economy"]!.AsObject()["CityCounts"] = new JsonObject
        {
            ["ViewerEmpireIndex"] = 1,
            ["Turn"] = 252,
            ["SandboxFrame"] = 79,
            ["SettlementCount"] = 0,
            ["CityCount"] = 0,
            ["ArmyCount"] = 1,
            ["OccupiedCityCount"] = 2.0,
            ["CapturedCityCount"] = 0
        };
        v["Map"]!.AsObject()["VisibleOccupiedCities"] = new JsonArray();
        v["Settlements"] = new JsonArray();
        var d = v["Diplomacy"]!.AsObject();
        d["MajorRelations"]!.AsArray()[0]!.AsObject()["Conflict"] = new JsonObject
        {
            ["ViewerEmpireIndex"] = 1,
            ["PartnerEmpireIndex"] = 0,
            ["SurrenderSlotsRead"] = true
        };
        d["SurrenderPropositions"] = new JsonArray(new JsonObject
        {
            ["WinnerEmpireIndex"] = 0,
            ["LoserEmpireIndex"] = 1,
            ["EmpireToFill"] = 1,
            ["PoolAllocationIndex"] = 0,
            ["EditorSlot"] = "CurrentSurrenderToOtherProposition",
            ["ReceivesEdits"] = true,
            ["Status"] = "None",
            ["IsForced"] = true,
            ["ProposedAtTurn"] = 0,
            ["MustIncludeDemands"] = true,
            ["WinnerWarScore"] = 12.5,
            ["WinnerWarScoreExact"] = 12.501,
            ["OverallDemandCost"] = 99,
            ["OverallDemandCostExact"] = 0,
            ["DemandTerms"] = new JsonArray(new JsonObject { ["private"] = "never include this" })
        });
        return v;
    }

    private static void ExpectInvalidData(Action act, string msg, string? substr = null)
    {
        try { act(); }
        catch (InvalidDataException ex)
        {
            if (substr != null)
                ScenarioJson.Check(ex.Message.Contains(substr, StringComparison.OrdinalIgnoreCase),
                    $"{msg} (expected '{substr}', got '{ex.Message}')");
            return;
        }
        throw new InvalidOperationException("Expected InvalidDataException: " + msg);
    }

    private static void WriteGzip(string path, string json)
    {
        byte[] bytes = ScenarioJson.Utf8NoBom.GetBytes(json);
        using var fs = File.Create(path);
        using var gz = new GZipStream(fs, CompressionMode.Compress);
        gz.Write(bytes, 0, bytes.Length);
    }

    private static void TestSharedCostRequiresThisSeatAndExactData(string release)
    {
        var v = Seat();
        var p = new JsonObject
        {
            ["EmpireIndex"] = 1,
            ["DefinitionName"] = "Project_One",
            ["Status"] = "InConstruction",
            ["IsAllocated"] = true,
            ["VisibleSiteOnly"] = false,
            ["CostExact"] = 0,
            ["InvestedExact"] = 17.125,
            ["ProductionGainPerTurnExact"] = null,
            ["ProductionGainRatio"] = 1.2,
            ["RawProductionTimer"] = 0 - 2,
            ["IsFrozen"] = true,
            ["ParticipantsObserved"] = true,
            ["ParticipatingSettlementGuids"] = new JsonArray(),
            ["ParticipationDefinitionName"] = "Build_This"
        };
        v["WondersAndProjects"] = new JsonObject { ["EmpireWideConstructions"] = new JsonArray(p) };
        v["Settlements"] = new JsonArray(new JsonObject
        {
            ["SettlementGuid"] = 849,
            ["Status"] = "City",
            ["AvailableConstructions"] = new JsonArray(new JsonObject { ["DefinitionName"] = "Build_This", ["IsAvailable"] = false })
        });
        var values = ReadbackPort.Expected(v, "project", release, project: "Project_One", city: 849);
        var want = new JsonObject
        {
            ["seat"] = 1, ["turn"] = 252, ["cityId"] = 849, ["ownProjectCost"] = 0, ["invested"] = 17.125,
            ["productionPerTurn"] = null, ["productionTimer"] = 0 - 2, ["frozen"] = true,
            ["participating"] = false, ["isAvailable"] = false
        };
        ScenarioJson.Check(ReadbackPort.Equal(want, values), "v4 project reading mismatch");

        (string Key, JsonNode Val)[] muts =
        {
            ("EmpireIndex", JsonValue.Create(0)!),
            ("IsAllocated", JsonValue.Create(false)!),
            ("VisibleSiteOnly", JsonValue.Create(true)!),
            ("ParticipatingSettlementGuids", new JsonArray(222)),
            ("CostExact", JsonValue.Create(false)!)
        };
        foreach (var (k, x) in muts)
        {
            JsonNode? old = p[k]?.DeepClone();
            p[k] = x.DeepClone();
            ExpectInvalidData(() => ReadbackPort.Expected(v, "project", release, project: "Project_One", city: 849),
                $"project mutation {k} must fail");
            p[k] = old;
        }
        p["ParticipantsObserved"] = null;
        ScenarioJson.Check(ReadbackPort.Expected(v, "project", release, project: "Project_One", city: 849)["participating"] == null,
            "unknown ParticipantsObserved must return null");

        v["Meta"]!.AsObject()["BridgeVersion"] = release;
        (int Timer, bool? Frozen, int? Shown)[] timerCases =
        {
            (0 - 2, true, null),
            (1, true, null),
            (int.MaxValue, false, null),
            (NegOne, null, null),
            (0, false, 0),
            (12, false, 12)
        };
        foreach (var (timer, frozen, shown) in timerCases)
        {
            p["RawProductionTimer"] = timer;
            p["IsFrozen"] = frozen.HasValue ? JsonValue.Create(frozen.Value) : null;
            var res = ReadbackPort.Expected(v, "project", release, project: "Project_One", city: 849);
            bool ok = shown.HasValue
                ? res["productionTimer"] != null && ScenarioJson.IsExactInt(res["productionTimer"], out long tv) && tv == shown.Value
                : res["productionTimer"] == null;
            ScenarioJson.Check(ok, $"v5 timer mask failed for ({timer}, {frozen})");
        }
        ExpectInvalidData(() => ReadbackPort.Expected(v, "project", release, project: "Project_One", city: 999),
            "unknown city must fail");
    }

    private static void TestLegacyHiddenCenterMetadataDisqualifiesInput()
    {
        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_test_rb_occ_");
        Directory.CreateDirectory(tmp);
        try
        {
            var v = Negotiation();
            v["Meta"]!.AsObject()["OwnOccupiedHomeCities"] = new JsonArray(new JsonObject
            {
                ["Name"] = "hidden", ["CenterX"] = 3, ["CenterY"] = 2, ["IsCenterVisible"] = false
            });
            WriteGzip(Path.Combine(tmp, "human_view.json.gz"), v.ToJsonString(ScenarioJson.CompactJson));
            ExpectInvalidData(() => AuditPort.ValidatePlayer(tmp, 1, 252, null),
                "legacy hidden occupied-city metadata rejected", "occupied-city metadata");
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
    }

    private static void TestControlUsesItsFrameNotCapUsageOrRosterLengths(string release)
    {
        var v = Negotiation();
        var answer = ReadbackPort.Expected(v, "control", release);
        var want = new JsonObject
        {
            ["seat"] = 1, ["turn"] = 252, ["eliminationCountdown"] = 4,
            ["controlledSettlements"] = 0, ["controlledCities"] = 0, ["ownArmies"] = 1,
            ["occupiedCityCount"] = 2, ["capturedCityCount"] = 0, ["visibleOccupiedCenterTiles"] = new JsonArray()
        };
        ScenarioJson.Check(ReadbackPort.Equal(want, answer), "control baseline mismatch");
        var withNull = answer.DeepClone().AsObject();
        withNull["visibleOccupiedCenterTiles"] = null;
        ScenarioJson.Check(!ReadbackPort.Score(answer, withNull)["Exact"]!.GetValue<bool>(),
            "empty list must not match null");

        v["Meta"]!.AsObject()["EliminationCountdown"] = NegOne;
        v["Map"]!.AsObject().Remove("VisibleOccupiedCities");
        var counts = v["Economy"]!.AsObject()["CityCounts"]!.AsObject();
        counts["ArmyCount"] = null;
        counts["CityCount"] = null;
        var row = ReadbackPort.Expected(v, "control", release);
        ScenarioJson.Check(row["visibleOccupiedCenterTiles"] == null && row["ownArmies"] == null &&
                           row["controlledCities"] == null &&
                           ScenarioJson.IsExactInt(row["eliminationCountdown"], out long ec) && ec == NegOne,
            "negative eliminationCountdown and null counters preserved");

        v["Meta"]!.AsObject().Remove("EliminationCountdown");
        v["Economy"]!.AsObject().Remove("CityCounts");
        var stripped = ReadbackPort.Expected(v, "control", release);
        ScenarioJson.Check(stripped.All(kv => kv.Key is "seat" or "turn" || kv.Value == null),
            "absent counters must stay null");

        (string Key, JsonNode Val)[] bads =
        {
            ("ViewerEmpireIndex", JsonValue.Create(2)!),
            ("ViewerEmpireIndex", JsonValue.Create(true)!),
            ("SandboxFrame", JsonValue.Create(78)!),
            ("Turn", JsonValue.Create(253)!),
            ("ArmyCount", JsonValue.Create(false)!)
        };
        foreach (var (k, b) in bads)
        {
            var copy = Negotiation();
            copy["Economy"]!.AsObject()["CityCounts"]!.AsObject()[k] = b.DeepClone();
            ExpectInvalidData(() => ReadbackPort.Expected(copy, "control", release), $"bad CityCounts.{k} rejected");
        }
    }

    private static void TestControlCentersRequireLiveTilesAndMatchingPublicTerritories(string release)
    {
        var v = Negotiation();
        var m = v["Map"]!.AsObject();
        m["VisibleOccupiedCities"] = new JsonArray(new JsonObject
        {
            ["OriginalEmpireIndex"] = 1, ["ControllerEmpireIndex"] = 0,
            ["CenterTileIndex"] = 23, ["TerritoryIndex"] = 7, ["SettlementGuid"] = 321, ["IsCaptured"] = true
        });
        m["ExploredTerritories"] = new JsonArray(new JsonObject
        {
            ["TerritoryIndex"] = 7, ["SettlementGuid"] = 321, ["OwnerEmpireIndex"] = 0,
            ["Claimed"] = true, ["IsOwnedByCity"] = true, ["SettlementStatus"] = "City", ["SettlementCenterTileIndex"] = 23
        });
        m["ExploredHexTiles"] = new JsonArray(new JsonObject
        {
            ["TileIndex"] = 23, ["TerritoryIndex"] = 7, ["VisibilityState"] = "LiveVisible", ["Column"] = 3, ["Row"] = 2
        });
        var tiles = ReadbackPort.Expected(v, "control", release)["visibleOccupiedCenterTiles"]!.AsArray();
        ScenarioJson.Check(tiles.Count == 1 && ScenarioJson.IsExactInt(tiles[0], out long t0) && t0 == 23,
            "live occupied center tile 23");

        (string Src, string Key, JsonNode? Bad)[] muts =
        {
            ("VisibleOccupiedCities", "ControllerEmpireIndex", JsonValue.Create(3)),
            ("VisibleOccupiedCities", "OriginalEmpireIndex", JsonValue.Create(0)),
            ("ExploredHexTiles", "VisibilityState", JsonValue.Create("Explored")),
            ("ExploredTerritories", "SettlementCenterTileIndex", JsonValue.Create(18)),
            ("ExploredTerritories", "OwnerEmpireIndex", null),
            ("ExploredTerritories", "SettlementGuid", JsonValue.Create(9))
        };
        foreach (var (src, key, bad) in muts)
        {
            var r = m[src]!.AsArray()[0]!.AsObject();
            JsonNode? old = r[key]?.DeepClone();
            r[key] = bad?.DeepClone();
            ExpectInvalidData(() => ReadbackPort.Expected(v, "control", release), $"{src}.{key} rejected");
            r[key] = old;
        }
        var dupRow = m["VisibleOccupiedCities"]!.AsArray()[0]!.DeepClone();
        m["VisibleOccupiedCities"]!.AsArray().Add(dupRow);
        ExpectInvalidData(() => ReadbackPort.Expected(v, "control", release), "duplicate occupied city rejected");
    }

    private static void TestPeaceNeverUsesRetainedSubmissionFieldsOnPrivateEditor(string release)
    {
        var v = Negotiation();
        var p = v["Diplomacy"]!.AsObject()["SurrenderPropositions"]!.AsArray()[0]!.AsObject();
        var answer = ReadbackPort.Expected(v, "peace", release, other: 0);
        var want = new JsonObject
        {
            ["seat"] = 1, ["turn"] = 252, ["other"] = 0, ["status"] = "None", ["direction"] = "propose",
            ["sender"] = null, ["winner"] = 0, ["loser"] = 1, ["editor"] = 1, ["submittedTurn"] = null,
            ["forced"] = null, ["mustIncludeDemands"] = true, ["winnerWarScore"] = 12.501, ["demandCost"] = 0
        };
        ScenarioJson.Check(ReadbackPort.Equal(want, answer), "private peace editor reading");
        var withNull = answer.DeepClone().AsObject();
        withNull["status"] = null;
        ScenarioJson.Check(!ReadbackPort.Score(answer, withNull)["Exact"]!.GetValue<bool>(), "null status rejected");

        p["ReceivesEdits"] = false;
        ExpectInvalidData(() => ReadbackPort.Expected(v, "peace", release, other: 0), "inactive editor rejected");

        p["ReceivesEdits"] = true;
        p["WinnerEmpireIndex"] = 1;
        p["LoserEmpireIndex"] = 0;
        p["EditorSlot"] = "ForcedOtherToSurrenderProposition";
        p["MustIncludeDemands"] = false;
        var forcedDraft = ReadbackPort.Expected(v, "peace", release, other: 0);
        ScenarioJson.Check(forcedDraft["direction"]!.GetValue<string>() == "force" &&
                           forcedDraft["mustIncludeDemands"]!.GetValue<bool>() == false,
            "forced draft direction and mustIncludeDemands");

        p["DemandTerms"] = new JsonArray();
        ScenarioJson.Check(ReadbackPort.Expected(v, "peace", release, other: 0)["mustIncludeDemands"] == null,
            "empty DemandTerms yields null mustIncludeDemands");
    }

    private static void TestPeaceSubmittedTurnAndDirectionFollowVisibleOffer(string release)
    {
        var v = Negotiation();
        var p = v["Diplomacy"]!.AsObject()["SurrenderPropositions"]!.AsArray()[0]!.AsObject();
        p["Status"] = "Proposed"; p["EditorSlot"] = null; p["ReceivesEdits"] = null; p["EmpireToFill"] = 0;
        var r1 = ReadbackPort.Expected(v, "peace", release, other: 0);
        ScenarioJson.Check(ScenarioJson.IsExactInt(r1["sender"], out long s1) && s1 == 0 &&
                           ScenarioJson.IsExactInt(r1["submittedTurn"], out long t1) && t1 == 0 &&
                           r1["direction"]!.GetValue<string>() == "incoming" &&
                           r1["forced"]!.GetValue<bool>() && r1["mustIncludeDemands"] == null,
            "incoming forced surrender");

        p["IsForced"] = false; p["ProposedAtTurn"] = 252; p["EmpireToFill"] = 1;
        var r2 = ReadbackPort.Expected(v, "peace", release, other: 0);
        ScenarioJson.Check(ScenarioJson.IsExactInt(r2["sender"], out long s2) && s2 == 1 &&
                           ScenarioJson.IsExactInt(r2["submittedTurn"], out long t2) && t2 == 252 &&
                           r2["direction"]!.GetValue<string>() == "outgoing" &&
                           r2["forced"]!.GetValue<bool>() == false,
            "outgoing unforced surrender");

        p["IsForced"] = null; p["EmpireToFill"] = NegOne;
        var r3 = ReadbackPort.Expected(v, "peace", release, other: 0);
        ScenarioJson.Check(new[] { "sender", "submittedTurn", "forced", "direction", "editor" }.All(k => r3[k] == null),
            "unknown IsForced & unset editor clear directional fields");
    }

    private static void TestPeaceRejectsAbsentHiddenAmbiguousAndCrossSeatTargets(string release)
    {
        foreach (int bad in new[] { NegOne, 1, 2, 3, 9 })
            ExpectInvalidData(() => ReadbackPort.Expected(Negotiation(), "peace", release, other: bad),
                $"bad peace partner {bad}");
        Action<JsonObject>[] muts =
        {
            d => d["SurrenderPropositions"]!.AsArray().Clear(),
            d => d["SurrenderPropositions"]!.AsArray().Add(d["SurrenderPropositions"]!.AsArray()[0]!.DeepClone()),
            d => d["SurrenderPropositions"]!.AsArray()[0]!.AsObject()["EmpireToFill"] = 0,
            d =>
            {
                var p = d["SurrenderPropositions"]!.AsArray()[0]!.AsObject();
                p["WinnerEmpireIndex"] = 2;
                p["LoserEmpireIndex"] = 0;
            },
            d => d["MajorRelations"]!.AsArray()[0]!.AsObject()["Conflict"]!.AsObject()["ViewerEmpireIndex"] = 2,
            d => d["MajorRelations"]!.AsArray()[0]!.AsObject()["Conflict"]!.AsObject()["SurrenderSlotsRead"] = false,
            d => d["GrievanceViewerEmpireIndex"] = 2
        };
        foreach (var mut in muts)
        {
            var v = Negotiation();
            mut(v["Diplomacy"]!.AsObject());
            ExpectInvalidData(() => ReadbackPort.Expected(v, "peace", release, other: 0), "invalid peace diplomacy state");
        }
    }
}
