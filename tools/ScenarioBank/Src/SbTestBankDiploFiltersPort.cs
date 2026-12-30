using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_bank_diplomacy_filters.py.
/// Exercises BankPort.Facts and BankPort.FindCandidates across all 8 R20 diplomacy filters.
/// </summary>
public static class SbTestBankDiploFiltersPort
{
    private const long NoneIndex = 0L - 1L;

    private static JsonObject MinimalView(long seat, Action<JsonObject>? patchDip = null)
    {
        var dip = new JsonObject
        {
            ["MajorRelations"] = new JsonArray(),
            ["KnownMinorFactions"] = new JsonArray(),
            ["SurrenderPropositions"] = new JsonArray(),
            ["Demands"] = new JsonArray(),
            ["Grievances"] = new JsonArray(),
            ["PendingGifts"] = new JsonArray(),
            ["LiegeEmpireIndex"] = NoneIndex,
            ["VassalEmpireIndices"] = new JsonArray(),
            ["ExpansionActive"] = false
        };
        patchDip?.Invoke(dip);
        return new JsonObject
        {
            ["Meta"] = new JsonObject
            {
                ["EmpireIndex"] = seat,
                ["NumberOfMajorEmpires"] = 4,
                ["IsAlive"] = true,
                ["Turn"] = 120,
                ["WorldWidth"] = 80,
                ["WorldHeight"] = 50,
                ["OwnFame"] = 500.0
            },
            ["Military"] = new JsonObject
            {
                ["OwnArmies"] = new JsonArray(),
                ["OwnSquadrons"] = new JsonArray(),
                ["ActiveBattles"] = new JsonArray(),
                ["ActiveSieges"] = new JsonArray(),
                ["VisibleForeignArmies"] = new JsonArray(),
                ["AirportTileIndices"] = new JsonArray()
            },
            ["Economy"] = new JsonObject
            {
                ["MoneyStock"] = 100.0,
                ["InfluenceStock"] = 50.0,
                ["CityCountingTowardCap"] = 1,
                ["Resources"] = new JsonArray(),
                ["MercenaryInfos"] = new JsonArray()
            },
            ["Technology"] = new JsonObject { ["CompletedCount"] = 5 },
            ["EraAndCulture"] = new JsonObject
            {
                ["CurrentEraIndex"] = 2,
                ["CurrentFactionName"] = "Faction_Era2_Romans",
                ["CurrentFactionLocalizedName"] = "Romans",
                ["EraStarsEarned"] = 3,
                ["IsNextEraUnlocked"] = false,
                ["NextFactionName"] = ""
            },
            ["CultureAndCivics"] = new JsonObject
            {
                ["Civics"] = new JsonArray(),
                ["ActiveOsmosisEvents"] = new JsonArray()
            },
            ["EventsAndNotifications"] = new JsonObject { ["PendingNarrativeEvents"] = new JsonArray() },
            ["Settlements"] = new JsonArray(),
            ["Map"] = new JsonObject
            {
                ["ExploredHexTiles"] = new JsonArray(),
                ["ExploredTerritories"] = new JsonArray()
            },
            ["Diplomacy"] = dip
        };
    }

    private static bool IntEq(JsonNode? node, long expected) =>
        ScenarioJson.IsExactInt(node, out long actual) && actual == expected;

    private static void TestFactsExtractsAllEightDiplomacyStates()
    {
        JsonObject rich = BankPort.Facts(MinimalView(1, dip =>
        {
            dip["ExpansionActive"] = true;
            dip["LiegeEmpireIndex"] = 0;
            dip["VassalEmpireIndices"] = new JsonArray(2);
            dip["SurrenderPropositions"] = new JsonArray(new JsonObject
            {
                ["WinnerEmpireIndex"] = 1, ["LoserEmpireIndex"] = 3,
                ["EmpireToFill"] = 1, ["Status"] = "Proposed",
                ["IsForced"] = false, ["EditorSlot"] = null
            });
            dip["PendingGifts"] = new JsonArray(new JsonObject
            {
                ["InitiatorEmpireIndex"] = 3, ["OtherEmpireIndex"] = 1, ["Status"] = "Proposed"
            });
            dip["Grievances"] = new JsonArray(new JsonObject
            {
                ["AggrievedEmpireIndex"] = 1, ["OffenderEmpireIndex"] = 3, ["Status"] = "Active"
            });
            dip["Demands"] = new JsonArray(new JsonObject
            {
                ["InitiatorEmpireIndex"] = 3, ["TargetEmpireIndex"] = 1, ["Status"] = "Valid"
            });
            dip["MajorRelations"] = new JsonArray(new JsonObject
            {
                ["OtherEmpireIndex"] = 3, ["DiplomaticState"] = "Peace", ["IsAtWar"] = false,
                ["PendingTreatyPropositions"] = new JsonArray(new JsonObject
                {
                    ["SignerEmpireIndex"] = 1, ["PropositionStatus"] = "Proposed"
                }),
                ["PendingAgreementProposition"] = null,
                ["PendingConsulateProposition"] = null,
                ["AvailableActions"] = new JsonArray(),
                ["ExternalTrade"] = new JsonObject { ["Offers"] = new JsonArray() }
            });
            dip["KnownMinorFactions"] = new JsonArray(new JsonObject
            {
                ["MinorEmpireIndex"] = 5,
                ["MyPatronageStockExact"] = 25.0,
                ["MyPatronageNetExact"] = 2.0,
                ["PatronageLevel"] = 1,
                ["CampRequests"] = new JsonArray()
            });
        }));
        ScenarioJson.Check(IntEq(rich["PeaceOffers"], 1), "rich PeaceOffers");
        ScenarioJson.Check(IntEq(rich["PendingTreaties"], 1), "rich PendingTreaties");
        ScenarioJson.Check(IntEq(rich["PendingGifts"], 1), "rich PendingGifts");
        ScenarioJson.Check(IntEq(rich["Grievances"], 1), "rich Grievances");
        ScenarioJson.Check(IntEq(rich["Demands"], 1), "rich Demands");
        ScenarioJson.Check(ScenarioJson.GetBoolOrFalse(rich, "IsVassal"), "rich IsVassal");
        JsonArray? vassals = ScenarioJson.GetArr(rich, "Vassals");
        ScenarioJson.Check(vassals != null && vassals.Count == 1 && IntEq(vassals[0], 2), "rich Vassals == [2]");
        ScenarioJson.Check(IntEq(rich["MinorPatronage"], 1), "rich MinorPatronage");
        ScenarioJson.Check(ScenarioJson.GetBoolOrFalse(rich, "ExpansionActive"), "rich ExpansionActive");

        JsonObject plain = BankPort.Facts(MinimalView(0));
        ScenarioJson.Check(IntEq(plain["PeaceOffers"], 0), "plain PeaceOffers");
        ScenarioJson.Check(IntEq(plain["PendingTreaties"], 0), "plain PendingTreaties");
        ScenarioJson.Check(IntEq(plain["PendingGifts"], 0), "plain PendingGifts");
        ScenarioJson.Check(IntEq(plain["Grievances"], 0), "plain Grievances");
        ScenarioJson.Check(IntEq(plain["Demands"], 0), "plain Demands");
        ScenarioJson.Check(!ScenarioJson.GetBoolOrFalse(plain, "IsVassal"), "plain IsVassal false");
        JsonArray? plainVassals = ScenarioJson.GetArr(plain, "Vassals");
        ScenarioJson.Check(plainVassals != null && plainVassals.Count == 0, "plain Vassals empty");
        ScenarioJson.Check(IntEq(plain["MinorPatronage"], 0), "plain MinorPatronage");
        ScenarioJson.Check(!ScenarioJson.GetBoolOrFalse(plain, "ExpansionActive"), "plain ExpansionActive false");
    }

    private static void TestFindFiltersMatchAndExcludeEachDiplomacyFlag(string tmp)
    {
        JsonObject sPlain = BankPort.Facts(MinimalView(0));
        JsonObject sSurrender = BankPort.Facts(MinimalView(1, d => d["SurrenderPropositions"] = new JsonArray(new JsonObject
        {
            ["WinnerEmpireIndex"] = 1, ["LoserEmpireIndex"] = 2, ["EmpireToFill"] = 1,
            ["Status"] = "Proposed", ["IsForced"] = false, ["EditorSlot"] = null
        })));
        JsonObject sTreaty = BankPort.Facts(MinimalView(2, d => d["MajorRelations"] = new JsonArray(new JsonObject
        {
            ["OtherEmpireIndex"] = 0, ["DiplomaticState"] = "Peace", ["IsAtWar"] = false,
            ["PendingTreatyPropositions"] = new JsonArray(),
            ["PendingAgreementProposition"] = new JsonObject { ["SignerEmpireIndex"] = 2, ["Status"] = "Proposed" },
            ["AvailableActions"] = new JsonArray(),
            ["ExternalTrade"] = new JsonObject { ["Offers"] = new JsonArray() }
        })));
        JsonObject sGift = BankPort.Facts(MinimalView(3, d => d["PendingGifts"] = new JsonArray(new JsonObject
        {
            ["InitiatorEmpireIndex"] = 0, ["OtherEmpireIndex"] = 3, ["Status"] = "Proposed"
        })));
        JsonObject sGrievance = BankPort.Facts(MinimalView(0, d => d["Grievances"] = new JsonArray(new JsonObject
        {
            ["AggrievedEmpireIndex"] = 0, ["OffenderEmpireIndex"] = 1, ["Status"] = "Active"
        })));
        JsonObject sDemand = BankPort.Facts(MinimalView(1, d => d["Demands"] = new JsonArray(new JsonObject
        {
            ["InitiatorEmpireIndex"] = 1, ["TargetEmpireIndex"] = 2, ["Status"] = "Enforced"
        })));
        JsonObject sVassal = BankPort.Facts(MinimalView(2, d => d["VassalEmpireIndices"] = new JsonArray(3)));
        JsonObject sMinor = BankPort.Facts(MinimalView(3, d => d["KnownMinorFactions"] = new JsonArray(new JsonObject
        {
            ["MinorEmpireIndex"] = 4, ["MyPatronageStockExact"] = 10.0, ["CampRequests"] = new JsonArray()
        })));
        JsonObject sDlc = BankPort.Facts(MinimalView(0, d => d["ExpansionActive"] = true));

        var indexDoc = new JsonObject
        {
            ["Schema"] = 1,
            ["Scope"] = "operator",
            ["Rows"] = new JsonArray(
                new JsonObject
                {
                    ["SourceTitle"] = "t10", ["SourceTurn"] = 10, ["SourceFile"] = "t10.ctr",
                    ["SourceSha256"] = new string('a', 64), ["Verified"] = true, ["Fingerprint"] = new string('A', 64),
                    ["Seats"] = new JsonArray(sPlain, sSurrender, sTreaty, sGift)
                },
                new JsonObject
                {
                    ["SourceTitle"] = "t20", ["SourceTurn"] = 20, ["SourceFile"] = "t20.ctr",
                    ["SourceSha256"] = new string('b', 64), ["Verified"] = true, ["Fingerprint"] = new string('B', 64),
                    ["Seats"] = new JsonArray(sGrievance, sDemand, sVassal, sMinor)
                },
                new JsonObject
                {
                    ["SourceTitle"] = "t30", ["SourceTurn"] = 30, ["SourceFile"] = "t30.ctr",
                    ["SourceSha256"] = new string('c', 64), ["Verified"] = true, ["Fingerprint"] = new string('C', 64),
                    ["Seats"] = new JsonArray(sDlc)
                })
        };
        string indexPath = Path.Combine(tmp, "index.json");
        ScenarioJson.WriteJsonNew(indexPath, indexDoc, indented: false);
        JsonObject db = ScenarioJson.ReadStrictObject(indexPath);

        (string Name, BankPort.FindOptions Opt, long Turn, long Seat)[] cases =
        {
            ("surrender", new BankPort.FindOptions { Surrender = true }, 10, 1),
            ("pending_treaty", new BankPort.FindOptions { PendingTreaty = true }, 10, 2),
            ("gift", new BankPort.FindOptions { Gift = true }, 10, 3),
            ("grievance", new BankPort.FindOptions { Grievance = true }, 20, 0),
            ("demand", new BankPort.FindOptions { Demand = true }, 20, 1),
            ("vassal", new BankPort.FindOptions { Vassal = true }, 20, 2),
            ("minor_patronage", new BankPort.FindOptions { MinorPatronage = true }, 20, 3),
            ("dlc_expansion", new BankPort.FindOptions { DlcExpansion = true }, 30, 0)
        };
        foreach (var (name, opt, expectedTurn, expectedSeat) in cases)
        {
            var hits = BankPort.FindCandidates(db, opt);
            ScenarioJson.Check(hits.Count == 1, name + " matched unexpected count " + hits.Count);
            ScenarioJson.Check(IntEq(hits[0].Row["SourceTurn"], expectedTurn) && IntEq(hits[0].Seat["Seat"], expectedSeat),
                $"{name} matched wrong seat/turn");
        }

        // Negative combination must throw InvalidDataException.
        bool rejected = false;
        try { BankPort.FindCandidates(db, new BankPort.FindOptions { Surrender = true, DlcExpansion = true }); }
        catch (InvalidDataException) { rejected = true; }
        ScenarioJson.Check(rejected, "surrender + dlc_expansion must reject");

        // Unrecognized index schema must throw InvalidDataException.
        bool badSchema = false;
        try { BankPort.FindCandidates(new JsonObject { ["Schema"] = 2, ["Scope"] = "operator", ["Rows"] = new JsonArray() }, new BankPort.FindOptions()); }
        catch (InvalidDataException) { badSchema = true; }
        ScenarioJson.Check(badSchema, "bad schema rejected");
    }

    public static int RunSelfTest(string repoRoot)
    {
        _ = repoRoot;
        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_diplo_filters_");
        Directory.CreateDirectory(tmp);
        try
        {
            TestFactsExtractsAllEightDiplomacyStates();
            TestFindFiltersMatchAndExcludeEachDiplomacyFlag(tmp);
            Console.WriteLine("SbTestBankDiploFiltersPort self-test: 2/2 suites passed");
            return 0;
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }
}
