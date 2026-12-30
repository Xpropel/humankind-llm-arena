using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_forwarding.py.
/// Exercises BankPort.CheckPayload, BankPort.Received, and SeatOptionsPort exact-quote logic.
/// </summary>
public static class SbTestForwardingPort
{
    private const long NoneIndex = 0L - 1L;

    private static void ExpectInvalid(Action act, string label)
    {
        bool threw = false;
        try { act(); }
        catch (InvalidDataException) { threw = true; }
        ScenarioJson.Check(threw, "expected InvalidDataException: " + label);
    }

    private static JsonObject Site()
    {
        var site = new JsonObject
        {
            ["Column"] = 0, ["Row"] = 1, ["TileIndex"] = 3, ["DepositIndex"] = 0,
            ["AlreadyExtracted"] = false, ["ExtractorDefinitionName"] = "Pit",
            ["NormalizedResourceId"] = "stone",
            ["CanBuyWithMoney"] = true, ["CanBuyWithInfluence"] = false, ["CanBuyWithPopulation"] = true,
            ["MoneyTotalExact"] = 100000.002, ["MoneyTotalCost"] = 100000, ["PopulationCost"] = 0
        };
        var deposit = new JsonObject
        {
            ["Column"] = 0, ["Row"] = 1, ["TileIndex"] = 3, ["DepositIndex"] = 0,
            ["ExtractorStateKnown"] = true, ["TerritoryIndex"] = 2, ["OwnerEmpireIndex"] = 0,
            ["IsRansacked"] = false, ["ResourceName"] = "R1", ["HasExtractor"] = false
        };
        var quote = new JsonObject
        {
            ["ViewerEmpireIndex"] = 0, ["OwnerEmpireIndex"] = 0, ["TileIndex"] = 3, ["DepositIndex"] = 0,
            ["FailureFlags"] = "None", ["AffinityFlags"] = "None", ["Resource"] = "R1",
            ["Outcome"] = "BuildExtractorForMe", ["InfluenceCostExact"] = 2.003,
            ["InfluenceCost"] = 2, ["MoneyGainExact"] = 0
        };
        var meter = new JsonObject
        {
            ["ViewerEmpireIndex"] = 0, ["Turn"] = 3, ["FailureFlags"] = "None",
            ["CompletedInvestments"] = 0, ["Deposits"] = new JsonArray(quote),
            ["InfluenceCostExact"] = 2.003, ["InfluenceCost"] = 2
        };
        return new JsonObject
        {
            ["Meta"] = new JsonObject { ["EmpireIndex"] = 0, ["Turn"] = 3, ["NumberOfMajorEmpires"] = 4, ["WorldWidth"] = 3, ["WorldHeight"] = 2 },
            ["Settlements"] = new JsonArray(new JsonObject
            {
                ["Status"] = "City", ["SettlementGuid"] = 76,
                ["DepositDevelopmentOptions"] = new JsonArray(site)
            }),
            ["Map"] = new JsonObject
            {
                ["ExploredHexTiles"] = new JsonArray(new JsonObject
                {
                    ["Column"] = 0, ["Row"] = 1, ["TileIndex"] = 3, ["DepositIndex"] = 0,
                    ["VisibilityState"] = "LiveVisible", ["ResourceDepositIndex"] = 0
                }),
                ["ExploredTerritories"] = new JsonArray(new JsonObject
                {
                    ["TerritoryIndex"] = 2, ["OwnerEmpireIndex"] = 0,
                    ["ExploredResourceDeposits"] = new JsonArray(deposit)
                })
            },
            ["Economy"] = new JsonObject
            {
                ["InfluenceStockExact"] = 2.003, ["InfluenceStock"] = 2,
                ["Resources"] = new JsonArray(new JsonObject { ["MapResourceName"] = "R1", ["HasAppeared"] = true, ["Name"] = "stone" })
            },
            ["EraAndCulture"] = new JsonObject { ["AffinityOrientation"] = "Merchant", ["PowerInvestor"] = meter }
        };
    }

    private static void TestOperatorArchiveBindsEachPlayerPayload()
    {
        byte[][] payloads =
        {
            ScenarioJson.Utf8NoBom.GetBytes("{\"WantsToContinueSiege\":false}"),
            ScenarioJson.Utf8NoBom.GetBytes("{\"WantsToContinueSiege\":true}")
        };
        var report = new JsonObject
        {
            ["FingerprintVersion"] = BankPort.FingerprintVersion,
            ["Plan"] = new JsonObject { ["SeatCount"] = 2 },
            ["ArchiveSeatSha256"] = new JsonArray(
                ScenarioJson.Sha256HexUpper(payloads[0]),
                ScenarioJson.Sha256HexUpper(payloads[1]))
        };
        for (int i = 0; i < payloads.Length; i++)
        {
            byte[] p = payloads[i];
            BankPort.CheckPayload(p, report, i);
            ExpectInvalid(() => BankPort.CheckPayload(p, report, 1 - i), "swapped seat");
            ExpectInvalid(() => BankPort.CheckPayload(p, report, NoneIndex), "negative seat");
            // BankPort.CheckPayload takes strongly typed long seat (rejecting bool at compile time); also confirm JSON bool false is never an exact seat int.
            ScenarioJson.Check(!ScenarioJson.IsExactInt(JsonValue.Create(false), out _), "seat=false rejected as exact integer");
            var emptyHashes = (JsonObject)report.DeepClone();
            emptyHashes["ArchiveSeatSha256"] = new JsonArray();
            ExpectInvalid(() => BankPort.CheckPayload(p, emptyHashes, i), "empty hashes");
            var oldFp = (JsonObject)report.DeepClone();
            oldFp["FingerprintVersion"] = 10;
            ExpectInvalid(() => BankPort.CheckPayload(p, oldFp, i), "old FingerprintVersion");
        }
    }

    private static void TestUnknownSurrenderDirection()
    {
        var p = new JsonObject { ["Status"] = "None", ["EmpireToFill"] = 1, ["WinnerEmpireIndex"] = 2, ["LoserEmpireIndex"] = 1, ["IsForced"] = true };
        ScenarioJson.Check(SeatOptionsPort.IncomingSurrenders(new JsonArray(p.DeepClone()), 1) == 0, "Status=None => 0");
        p["Status"] = "Proposed";
        p["IsForced"] = null;
        ScenarioJson.Check(SeatOptionsPort.IncomingSurrenders(new JsonArray(p.DeepClone()), 1) == null, "IsForced null loser => null");
        ScenarioJson.Check(SeatOptionsPort.IncomingSurrenders(new JsonArray(p.DeepClone()), 2) == null, "IsForced null winner => null");
        ScenarioJson.Check(SeatOptionsPort.IncomingSurrenders(new JsonArray(p.DeepClone()), 3) == 0, "unrelated seat => 0");
        p["IsForced"] = false;
        ScenarioJson.Check(SeatOptionsPort.IncomingSurrenders(new JsonArray(p.DeepClone()), 2) == 1, "unforced winner => 1");
        p["IsForced"] = true;
        ScenarioJson.Check(SeatOptionsPort.IncomingSurrenders(new JsonArray(p.DeepClone()), 1) == 1, "forced loser => 1");
        p["EditorSlot"] = "CurrentSurrenderToOtherProposition";
        ScenarioJson.Check(SeatOptionsPort.IncomingSurrenders(new JsonArray(p.DeepClone()), 1) == null, "EditorSlot present => null");
    }

    private static void TestNativeDeliveryKeepsShortageAndLeechSeparate()
    {
        var offer = new JsonObject { ["PurchasedCount"] = 7, ["ReceivedCount"] = 4, ["SharedCount"] = 0 };
        ScenarioJson.Check(ScenarioJson.IsExactInt(BankPort.Received(offer), out long r1) && r1 == 4, "fallback ReceivedCount");
        var source = new JsonObject { ["Value"] = 7, ["ShortSupply"] = 2, ["LeechedResources"] = 2 };
        offer["ValidAccesses"] = new JsonArray(source.DeepClone());
        offer["FrozenAccesses"] = new JsonArray();
        ScenarioJson.Check(ScenarioJson.IsExactInt(BankPort.Received(offer), out long r2) && r2 == 3, "7 - 2 - 2 = 3");
        offer["FrozenAccesses"] = new JsonArray(source.DeepClone());
        ScenarioJson.Check(BankPort.Received(offer) == null, "both valid and frozen => null");
        offer["ValidAccesses"] = new JsonArray();
        ScenarioJson.Check(ScenarioJson.IsExactInt(BankPort.Received(offer), out long r3) && r3 == 0, "frozen only => 0");
        offer["SharedCount"] = 2;
        ScenarioJson.Check(BankPort.Received(offer) == null, "nonzero SharedCount => null");
        offer["SharedCount"] = 0;
        offer["FrozenAccesses"]![0]!["ShortSupply"] = 0 - 1;
        ScenarioJson.Check(BankPort.Received(offer) == null, "negative ShortSupply => null");
    }

    private static void TestMaterialsDoNotCoalesceUnknownAndZero()
    {
        ScenarioJson.Check(SeatOptionsPort.Reading(new JsonObject { ["Cost"] = 11, ["CostExact"] = 0 }, "Cost") == 0d, "CostExact=0 wins");
        ScenarioJson.Check(SeatOptionsPort.Reading(new JsonObject { ["Cost"] = null }, "Cost") == null, "null Cost => null");
        ScenarioJson.Check(SeatOptionsPort.Reading(new JsonObject { ["Cost"] = false }, "Cost") == null, "bool Cost => null");
        ScenarioJson.Check(SeatOptionsPort.Population(new[] { new JsonObject { ["Population"] = null } }) == null, "null pop => null");
        ScenarioJson.Check(SeatOptionsPort.Population(new[]
        {
            new JsonObject { ["Population"] = 5, ["LiveMeasures"] = new JsonObject { ["ExactYields"] = new JsonObject { ["Population"] = 0 } } }
        }) == 0m, "exact pop 0 wins");
        ScenarioJson.Check(SeatOptionsPort.IsDraft(new JsonObject { ["Status"] = "None", ["EditorSlot"] = "CurrentSurrenderToOtherProposition" }), "slot draft");
        ScenarioJson.Check(!SeatOptionsPort.IsDraft(new JsonObject { ["Status"] = "None" }), "plain None not draft");
        ScenarioJson.Check(!SeatOptionsPort.IsDraft(new JsonObject { ["Status"] = "Filling" }), "Filling not draft");
    }

    private static void TestNoSlotFallbackOrPriceForUnquotedTreaty()
    {
        var p = new JsonObject
        {
            ["EnactTreatyCosts"] = new JsonArray(null, 10, 7),
            ["EnactTreatyCostsExact"] = new JsonArray(null, 0, 7.001),
            ["EnactedTreaties"] = new JsonArray(),
            ["EnactTreatyFailures"] = new JsonArray("a=None", "b=None", "c=Rejected")
        };
        var opts = SeatOptionsPort.TreatyOptions(p);
        ScenarioJson.Check(opts.Count == 1 && opts[0].Name == "b" && opts[0].Price == 0d, "only b=0");
        ScenarioJson.GetArr(p, "EnactTreatyCostsExact")!.RemoveAt(0);
        ScenarioJson.Check(SeatOptionsPort.TreatyOptions(p).Count == 0, "mismatched lengths => empty");
    }

    private static void TestTwoPurchasesAndInvestmentAreIndependent()
    {
        JsonObject v = Site();
        JsonArray res = SeatOptionsPort.DepositOptions(v);
        ScenarioJson.Check(res.Count == 3, "cash + pop + invest");
        var cash = (JsonArray)res[0]!;
        var pop = (JsonArray)res[1]!;
        var inv = (JsonArray)res[2]!;
        ScenarioJson.Check(ScenarioJson.GetStrOrNull(cash[1] as JsonObject, "currency") == "Money" &&
            ScenarioJson.GetStrOrNull(cash[1] as JsonObject, "cityId") == "76" &&
            ScenarioJson.GetStrOrNull(cash[1] as JsonObject, "item") == "Pit" &&
            ScenarioJson.GetStrOrNull(cash[1] as JsonObject, "op") == "buyout", "cash buyout args");
        ScenarioJson.Check(ScenarioJson.IsNumber(cash[2]![3], out double cd) && Math.Abs(cd - 100000.002) < 1e-9, "cash exact price");
        ScenarioJson.Check(ScenarioJson.GetStrOrNull(pop[1] as JsonObject, "currency") == "Population" &&
            ScenarioJson.IsNumber(pop[2]![3], out double pd) && pd == 0d, "pop buyout price 0");
        ScenarioJson.Check(ScenarioJson.GetStrOrNull(inv[1] as JsonObject, "op") == "invest" &&
            ScenarioJson.IsStr(inv[2]![0], out string resId) && resId == "stone" &&
            ScenarioJson.IsExactInt(inv[2]![1], out long own) && own == 0 &&
            ScenarioJson.IsStr(inv[2]![2], out string mode) && mode == "build" &&
            ScenarioJson.IsNumber(inv[2]![3], out double ic) && Math.Abs(ic - 2.003) < 1e-9 &&
            ScenarioJson.IsNumber(inv[2]![4], out double mg) && mg == 0d &&
            inv[2]![5] == null, "invest quote tuple");

        v["Economy"]!["InfluenceStockExact"] = 2.002;
        ScenarioJson.Check(SeatOptionsPort.DepositOptions(v).Count == 2, "short influence drops invest");
        v["Economy"]!["InfluenceStockExact"] = null;
        ScenarioJson.Check(SeatOptionsPort.DepositOptions(v).Count == 2, "null influence drops invest");
        v["EraAndCulture"]!["AffinityOrientation"] = "Scientist";
        v["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"] = "ExploredFogged";
        ScenarioJson.Check(SeatOptionsPort.DepositOptions(v).Count == 0, "fogged non-merchant empty");
    }

    private static void TestAnonymousTerritoryAndUnconfirmedState()
    {
        JsonNode?[] badOwners = { null, false, -1, "missing" };
        foreach (JsonNode? val in badOwners)
        {
            JsonObject v = Site();
            var land = (JsonObject)v["Map"]!["ExploredTerritories"]![0]!;
            var dep = (JsonObject)land["ExploredResourceDeposits"]![0]!;
            var meter = (JsonObject)v["EraAndCulture"]!["PowerInvestor"]!;
            var q = (JsonObject)meter["Deposits"]![0]!;
            foreach (JsonObject row in new[] { land, dep, q })
            {
                if (val is JsonValue sv && sv.TryGetValue<string>(out string? s) && s == "missing") row.Remove("OwnerEmpireIndex");
                else row["OwnerEmpireIndex"] = val?.DeepClone();
            }
            ExpectInvalid(() => SeatOptionsPort.DepositOptions(v), "anonymous owner rejected");
            meter["Deposits"] = new JsonArray();
            ScenarioJson.Check(!SeatOptionsPort.DepositOptions(v).OfType<JsonArray>()
                .Any(row => ScenarioJson.GetStrOrNull(row[1] as JsonObject, "op") == "invest"), "no invest without owner");
        }

        JsonObject v2 = Site();
        v2["Map"]!["ExploredTerritories"]![0]!["ExploredResourceDeposits"]![0]!["HasExtractor"] = null;
        v2["Settlements"]![0]!["DepositDevelopmentOptions"]![0]!["AlreadyExtracted"] = null;
        ScenarioJson.Check(SeatOptionsPort.DepositOptions(v2).Count == 0, "unconfirmed extractor state empty");
        v2["EraAndCulture"]!["PowerInvestor"]!["Turn"] = 23;
        ExpectInvalid(() => SeatOptionsPort.DepositOptions(v2), "mismatched PowerInvestor turn");
    }

    private static void TestUnknownWarDoesNotCreatePeacetimeSkirmish()
    {
        JsonObject v = Site();
        var peer = new JsonObject
        {
            ["OtherEmpireIndex"] = 1, ["DiplomaticState"] = "Peace",
            ["AvailableActions"] = new JsonArray(), ["PendingTreatyPropositions"] = new JsonArray()
        };
        v["CultureAndCivics"] = new JsonObject { ["Civics"] = new JsonArray(), ["ActiveOsmosisEvents"] = new JsonArray() };
        v["Diplomacy"] = new JsonObject
        {
            ["MajorRelations"] = new JsonArray(peer), ["Demands"] = new JsonArray(),
            ["KnownMinorFactions"] = new JsonArray(), ["SurrenderPropositions"] = new JsonArray()
        };
        v["Military"] = new JsonObject
        {
            ["ActiveBattles"] = new JsonArray(new JsonObject { ["ViewerTurn"] = new JsonObject { ["EmpireIndex"] = 0 } }),
            ["VisibleForeignArmies"] = new JsonArray()
        };
        v["EventsAndNotifications"] = new JsonObject { ["PendingNarrativeEvents"] = new JsonArray() };

        (bool Present, JsonNode? Val, bool IsBool, bool BoolVal)[] cases =
        {
            (false, null, false, false),
            (true, null, false, false),
            (true, JsonValue.Create(false), true, false),
            (true, JsonValue.Create(true), true, true)
        };
        foreach (var (present, val, isBool, bv) in cases)
        {
            if (present) peer["IsAtWar"] = val?.DeepClone();
            else peer.Remove("IsAtWar");
            JsonObject summary = SeatOptionsPort.Actions(v);
            ScenarioJson.Check(ScenarioJson.IsBool(summary["WarStatusComplete"], out bool wsc) && wsc == isBool, "WarStatusComplete");
            if (isBool)
            {
                ScenarioJson.Check(ScenarioJson.IsBool(summary["Skirmish"], out bool sk) && sk == !bv, "Skirmish bool");
                ScenarioJson.Check(ScenarioJson.IsBool(summary["MultipleWars"], out bool mw) && !mw, "MultipleWars false");
            }
            else
            {
                ScenarioJson.Check(summary["Skirmish"] == null && summary["MultipleWars"] == null, "unknown war => null flags");
            }
        }
    }

    private static void TestDemandExactIntegerAndNativeScale()
    {
        var demand = new JsonObject
        {
            ["Index"] = 0, ["TargetEmpireIndex"] = 0, ["InitiatorEmpireIndex"] = 1,
            ["TurnCreated"] = 4, ["TargetGainType"] = "Money", ["Status"] = "Enforced",
            ["MoneyValue"] = 8, ["MoneyValueExact"] = 10, ["GrievanceCount"] = 1
        };
        var rel = new JsonObject
        {
            ["OtherEmpireIndex"] = 1, ["IsAtWar"] = false,
            ["AvailableActions"] = new JsonArray(new JsonObject
            {
                ["Action"] = "AcceptDemands", ["IsAvailable"] = true, ["CanAfford"] = true, ["FailureFlags"] = "None"
            })
        };
        var v = new JsonObject
        {
            ["Meta"] = new JsonObject { ["EmpireIndex"] = 0, ["Turn"] = 7 },
            ["Economy"] = new JsonObject { ["MoneyStockExact"] = 9.9999, ["FixedPointScale"] = 10000 },
            ["Diplomacy"] = new JsonObject { ["MajorRelations"] = new JsonArray(rel), ["Demands"] = new JsonArray(demand) }
        };
        JsonArray rows = SeatOptionsPort.DebtDecisions(v);
        ScenarioJson.Check(rows.Count == 1 &&
            ScenarioJson.IsExactInt(rows[0]![0], out long peer) && peer == 1 &&
            ScenarioJson.IsExactInt(rows[0]![1], out long amt) && amt == 10 &&
            ScenarioJson.IsNumber(rows[0]![2], out double bal) && Math.Abs(bal - (-0.0001)) < 1e-9,
            "exact demand balance");
        rel["IsAtWar"] = null;
        ScenarioJson.Check(SeatOptionsPort.DebtDecisions(v).Count == 0, "null IsAtWar => empty");
        rel["IsAtWar"] = false;
        v["Economy"]!["FixedPointScale"] = 1000;
        ScenarioJson.Check(SeatOptionsPort.DebtDecisions(v).Count == 0, "wrong FixedPointScale => empty");
        v["Economy"]!["FixedPointScale"] = 10000;
        demand["MoneyValueExact"] = 10.5;
        ScenarioJson.Check(SeatOptionsPort.DebtDecisions(v).Count == 0, "fractional MoneyValueExact => empty");
        demand["MoneyValueExact"] = 10;
        ScenarioJson.GetArr(v["Diplomacy"] as JsonObject, "Demands")!.Add(demand.DeepClone());
        ScenarioJson.Check(SeatOptionsPort.DebtDecisions(v).Count == 0, "duplicate demand index => empty");
    }

    public static int RunSelfTest(string repoRoot)
    {
        _ = repoRoot;
        TestOperatorArchiveBindsEachPlayerPayload();
        TestUnknownSurrenderDirection();
        TestNativeDeliveryKeepsShortageAndLeechSeparate();
        TestMaterialsDoNotCoalesceUnknownAndZero();
        TestNoSlotFallbackOrPriceForUnquotedTreaty();
        TestTwoPurchasesAndInvestmentAreIndependent();
        TestAnonymousTerritoryAndUnconfirmedState();
        TestUnknownWarDoesNotCreatePeacetimeSkirmish();
        TestDemandExactIntegerAndNativeScale();
        Console.WriteLine("SbTestForwardingPort self-test: 9/9 suites passed");
        return 0;
    }
}
