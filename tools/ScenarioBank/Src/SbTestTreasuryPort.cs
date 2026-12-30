using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_treasury.py exercising OutcomesPort.Measures.
/// Verifies that missing/null ConsecutiveTurnsInMoneyDeficit never becomes zero,
/// and DebtStability sums only native GameEffect_MajorEmpire_Bankrupt descriptor rows
/// on non-captured cities.
/// </summary>
public static class SbTestTreasuryPort
{
    private const string BankruptEffect = "GameEffect_MajorEmpire_Bankrupt";

    public static int RunSelfTest(string repoRoot)
    {
        _ = repoRoot;
        int passed = 0;

        TestRemovedCounterDoesNotBecomeZero();
        passed++;
        TestCityEffectsComeFromNativeDescriptor();
        passed++;
        TestNonCityAndExactStockReadings();
        passed++;

        Console.WriteLine($"SbTestTreasuryPort self-test: {passed}/3 passed");
        return 0;
    }

    private static JsonObject Snapshot() => new()
    {
        ["Meta"] = new JsonObject
        {
            ["EmpireIndex"] = 1,
            ["NumberOfMajorEmpires"] = 4,
            ["IsAlive"] = true
        },
        ["Economy"] = new JsonObject
        {
            ["CityCountingTowardCap"] = 1,
            ["MoneyStockExact"] = 30
        },
        ["Military"] = new JsonObject
        {
            ["ActiveBattles"] = new JsonArray(),
            ["OwnArmies"] = new JsonArray(),
            ["OwnSquadrons"] = new JsonArray()
        },
        ["EraAndCulture"] = new JsonObject
        {
            ["CurrentEraIndex"] = 1,
            ["EraStarsEarned"] = 4
        },
        ["Technology"] = new JsonObject
        {
            ["CompletedCount"] = 3
        },
        ["Diplomacy"] = new JsonObject
        {
            ["MajorRelations"] = new JsonArray(),
            ["SurrenderPropositions"] = new JsonArray()
        },
        ["Settlements"] = new JsonArray(new JsonObject
        {
            ["Status"] = "City",
            ["ConstructionQueue"] = new JsonArray(),
            ["AvailableConstructions"] = new JsonArray(),
            ["StabilityBreakdown"] = new JsonArray()
        })
    };

    private static void TestRemovedCounterDoesNotBecomeZero()
    {
        JsonObject v = Snapshot();
        ScenarioJson.Check(OutcomesPort.Measures(v)["DeficitEndings"] == null,
            "absent ConsecutiveTurnsInMoneyDeficit must remain null");

        JsonObject eco = v["Economy"]!.AsObject();
        eco["ConsecutiveTurnsInMoneyDeficit"] = null;
        ScenarioJson.Check(OutcomesPort.Measures(v)["DeficitEndings"] == null,
            "null ConsecutiveTurnsInMoneyDeficit must remain null");

        eco["ConsecutiveTurnsInMoneyDeficit"] = 0;
        ScenarioJson.Check(OutcomesPort.Measures(v)["DeficitEndings"] == 0d,
            "true zero ConsecutiveTurnsInMoneyDeficit must stay 0");

        eco["ConsecutiveTurnsInMoneyDeficit"] = 7;
        ScenarioJson.Check(OutcomesPort.Measures(v)["DeficitEndings"] == 7d,
            "positive ConsecutiveTurnsInMoneyDeficit must equal 7");

        eco["ConsecutiveTurnsInMoneyDeficit"] = "bad";
        bool badRejected = false;
        try { OutcomesPort.Measures(v); }
        catch (InvalidDataException) { badRejected = true; }
        ScenarioJson.Check(badRejected, "non-numeric ConsecutiveTurnsInMoneyDeficit must be rejected");
    }

    private static void TestCityEffectsComeFromNativeDescriptor()
    {
        JsonObject v = Snapshot();
        JsonObject city = v["Settlements"]!.AsArray()[0]!.AsObject();
        ScenarioJson.Check(OutcomesPort.Measures(v)["DebtStability"] == null,
            "empty StabilityBreakdown must yield null DebtStability");

        city["StabilityBreakdown"] = new JsonArray(
            new JsonObject
            {
                ["DescriptorName"] = BankruptEffect,
                ["Label"] = "Localized",
                ["Gain"] = -2,
                ["GainExact"] = -2.0625
            },
            new JsonObject
            {
                ["Label"] = BankruptEffect,
                ["Gain"] = 0 - 1
            },
            new JsonObject
            {
                ["DescriptorName"] = "Other",
                ["Label"] = BankruptEffect,
                ["Gain"] = -37
            });
        double? debt = OutcomesPort.Measures(v)["DebtStability"];
        ScenarioJson.Check(debt.HasValue && debt.Value == -3.0625d,
            "DebtStability must sum exact GainExact + fallback Label row and ignore Other descriptor");

        city["StabilityBreakdown"]!.AsArray().Add(new JsonObject
        {
            ["DescriptorName"] = BankruptEffect,
            ["Gain"] = null
        });
        ScenarioJson.Check(OutcomesPort.Measures(v)["DebtStability"] == null,
            "null Gain on matching descriptor must turn aggregate DebtStability into null");

        city["StabilityBreakdown"] = new JsonArray(
            new JsonObject
            {
                ["DescriptorName"] = BankruptEffect,
                ["Gain"] = 0
            });
        ScenarioJson.Check(OutcomesPort.Measures(v)["DebtStability"] == 0d,
            "true zero Bankrupt descriptor gain must remain 0");

        city["CityFlags"] = "Captured, Capital";
        ScenarioJson.Check(OutcomesPort.Measures(v)["DebtStability"] == null,
            "captured city must be excluded from DebtStability");
    }

    private static void TestNonCityAndExactStockReadings()
    {
        JsonObject v = Snapshot();
        v["Settlements"]!.AsArray().Add(new JsonObject
        {
            ["Status"] = "Camp",
            ["ConstructionQueue"] = new JsonArray(),
            ["AvailableConstructions"] = new JsonArray(),
            ["StabilityBreakdown"] = new JsonArray(
                new JsonObject { ["DescriptorName"] = BankruptEffect, ["Gain"] = 0 - 10 })
        });
        v["Economy"]!.AsObject()["MoneyStock"] = 25;
        var m = OutcomesPort.Measures(v);
        ScenarioJson.Check(m["ControlledCities"] == 1d, "camp must not count as ControlledCities");
        ScenarioJson.Check(m["DebtStability"] == null, "camp bankrupt effect must not count");
        ScenarioJson.Check(m["Money"] == 30d, "MoneyStockExact must take precedence over MoneyStock");
    }
}
