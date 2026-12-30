using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator;

public static class DeepRound19BHumanizeSimTagGameEffectsTests
{
    private sealed record SimFilter(int PathIdx, int Inv, string Elem);
    private sealed record SimProp(string Note, string TargetProp, int Op, int[] Consts, string[] Locals);
    private sealed record SimEffect(string[] Path, SimFilter[] Filters, SimProp[] Props);

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static byte[] BuildSimDescriptorBytes(
        string descriptorName,
        string startingType,
        IReadOnlyList<SimEffect> effects)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.ASCII);

        void WriteAlignedString(string s)
        {
            byte[] ascii = Encoding.ASCII.GetBytes(s);
            bw.Write(ascii.Length);
            bw.Write(ascii);
            int pad = ((ascii.Length + 3) & ~3) - ascii.Length;
            for (int i = 0; i < pad; i++) bw.Write((byte)0);
        }

        void WriteIntArray(int[] arr)
        {
            bw.Write(arr.Length);
            foreach (int v in arr) bw.Write(v);
        }

        bw.Write(0);
        WriteAlignedString(descriptorName);
        bw.Write(effects.Count);
        foreach (var eff in effects)
        {
            bw.Write(0);
            bw.Write(eff.Path.Length);
            foreach (string seg in eff.Path) WriteAlignedString(seg);
            bw.Write(eff.Filters.Length);
            foreach (var f in eff.Filters)
            {
                bw.Write(f.PathIdx);
                WriteAlignedString(string.Empty);
                bw.Write(f.Inv);
                WriteAlignedString(f.Elem);
            }
            WriteAlignedString(string.Empty);
            bw.Write(eff.Props.Length);
            foreach (var pr in eff.Props)
            {
                WriteAlignedString(pr.Note);
                WriteAlignedString(pr.TargetProp);
                bw.Write(pr.Op);
                WriteIntArray(Array.Empty<int>());
                WriteIntArray(pr.Consts);
                bw.Write(pr.Locals.Length);
                foreach (string lp in pr.Locals) WriteAlignedString(lp);
            }
        }
        WriteAlignedString("Category");
        WriteAlignedString(startingType);
        bw.Write(new byte[64]);
        return ms.ToArray();
    }

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = 0;
        int localFailed = 0;
        Run((name, test) =>
        {
            try
            {
                test();
                localPassed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                localFailed++;
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}\n{ex.StackTrace}");
            }
        });
        passed += localPassed;
        failed += localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR19B-1: HumanizeSimTag resolves GameEffect_Status_Settlement_Victorious (live bundle, custom enByKey, offline fallback) and fixes T420 civic descriptor leak", () =>
        {
            var emptyEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var sampleEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["%GameEffect_Status_Settlement_Victorious"] = "Victorious City",
                ["%GameEffect_Status_Settlement_Procession"] = "Procession",
                ["%GameEffect_Status_Settlement_TriumphedTitle"] = "Triumphant City",
                ["%Status_Settlement_CustomFestivalTitle"] = "Grand Festival"
            };

            // (a) Custom enByKey resolution (%GameEffect_Status_*Title, %GameEffect_Status_*, %Status_*Title)
            Assert(OfficialEnglishLocalization.HumanizeSimTag("GameEffect_Status_Settlement_Victorious", sampleEn) == "Victorious City" &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_Status_Settlement_Procession", sampleEn) == "Procession" &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_Status_Settlement_Triumphed", sampleEn) == "Triumphant City" &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_Status_Settlement_CustomFestival", sampleEn) == "Grand Festival",
                "HumanizeSimTag custom enByKey resolution for GameEffect_Status_* failed.");

            // (b) Offline SplitPascalCase fallback (zero raw GameEffect_Status_Settlement_Victorious)
            string offlineVictorious = OfficialEnglishLocalization.HumanizeSimTag("GameEffect_Status_Settlement_Victorious", emptyEn);
            string offlineProcession = OfficialEnglishLocalization.HumanizeSimTag("GameEffect_Status_Settlement_Procession", emptyEn);
            string offlineCityStatus = OfficialEnglishLocalization.HumanizeSimTag("GameEffect_Status_City_Celebration", emptyEn);
            Assert(offlineVictorious == "Victorious" &&
                   !offlineVictorious.Contains("GameEffect_", StringComparison.OrdinalIgnoreCase) &&
                   offlineProcession == "Procession" &&
                   offlineCityStatus == "Celebration",
                $"HumanizeSimTag offline fallback for GameEffect_Status_* failed: victorious='{offlineVictorious}', proc='{offlineProcession}', city='{offlineCityStatus}'.");

            // (c) End-to-end synthetic T420 civic descriptor regression check
            byte[] civicBytes = BuildSimDescriptorBytes(
                "Effect_Civics_VictoriousFoodTest",
                "Amplitude.Mercury.Simulation.MajorEmpire, Amplitude.Mercury.Firstpass",
                new[]
                {
                    new SimEffect(
                        new[] { "Cities" },
                        new[] { new SimFilter(0, 0, "GameEffect_Status_Settlement_Victorious") },
                        new[] { new SimProp("", "FoodProduced", 0, new[] { 5000 }, new[] { "PopulationAssignedToFood" }) })
                });

            var parsedCustom = OfficialEnglishLocalization.ParseSimulationDescriptorsForTest(civicBytes, sampleEn);
            var parsedOffline = OfficialEnglishLocalization.ParseSimulationDescriptorsForTest(civicBytes, emptyEn);
            Assert(parsedCustom.TryGetValue("Effect_Civics_VictoriousFoodTest", out string? fxCustom) &&
                   fxCustom!.Contains("+5 Food per PopulationAssignedToFood on Cities (Victorious City)", StringComparison.Ordinal) &&
                   !fxCustom.Contains("GameEffect_Status_Settlement_Victorious", StringComparison.OrdinalIgnoreCase),
                $"Custom-bundle civic descriptor leaked raw tag or formatted wrongly: '{fxCustom}'");
            Assert(parsedOffline.TryGetValue("Effect_Civics_VictoriousFoodTest", out string? fxOffline) &&
                   fxOffline!.Contains("+5 Food per PopulationAssignedToFood on Cities (Victorious)", StringComparison.Ordinal) &&
                   !fxOffline.Contains("GameEffect_Status_Settlement_Victorious", StringComparison.OrdinalIgnoreCase),
                $"Offline civic descriptor leaked raw tag or formatted wrongly: '{fxOffline}'");

            // (d) Live AssetBundle verification when installed on host
            bool hasLiveBundle = !string.IsNullOrWhiteSpace(OfficialEnglishLocalization.TryResolveExactEnKey("%GameEffect_Status_Settlement_Victorious"));
            if (hasLiveBundle)
            {
                string liveVictorious = OfficialEnglishLocalization.HumanizeSimTag("GameEffect_Status_Settlement_Victorious");
                string liveProcession = OfficialEnglishLocalization.HumanizeSimTag("GameEffect_Status_Settlement_Procession");
                Assert(liveVictorious == "Victorious City" &&
                       !liveVictorious.Contains("GameEffect_Status_Settlement_Victorious", StringComparison.OrdinalIgnoreCase) &&
                       liveProcession == "Procession",
                    $"Live AssetBundle HumanizeSimTag GameEffect_Status_* mismatch: victorious='{liveVictorious}', procession='{liveProcession}'.");
            }
        });

        runTest("DeepR19B-2: HumanizeSimTag resolves GameEffect_City_Overpopulated, GameEffect_CityGrowth_Starvation, Settlement/Territory, and Effect_EmpireBonus_* while preserving exact GameEffect_City & GameEffect_CityFlags_Capital", () =>
        {
            var emptyEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var sampleEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["%GameEffect_City_OverpopulatedTitle"] = "Overpopulated City",
                ["%GameEffect_CityGrowth_Starvation"] = "Starving City",
                ["%GameEffect_Settlement_TradeRoadGain"] = "Trade Route City",
                ["%GameEffect_Territory_BorderBonusTitle"] = "Border Territory",
                ["%Effect_EmpireBonus_ContainerShipTitle"] = "Container Shipping",
                ["%Effect_EmpireBonus_Strategic04_CoalAccessTitle"] = "Coal Generators"
            };

            // (a) Offline fallback for GameEffect_City_*, GameEffect_CityGrowth_*, GameEffect_Settlement*, GameEffect_Territory*, Effect_EmpireBonus_*
            Assert(OfficialEnglishLocalization.HumanizeSimTag("GameEffect_City_Overpopulated", emptyEn) == "Overpopulated" &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_CityGrowth_Starvation", emptyEn) == "Starvation" &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_Settlement_Ransack", emptyEn) == "Ransack" &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_Settlement", emptyEn) == "Settlement" &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_Territory_BorderBonus", emptyEn) == "Border Bonus" &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_Territory", emptyEn) == "Territory" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_EmpireBonus_ContainerShip", emptyEn) == "Container Ship" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_EmpireBonus_Strategic04_CoalAccess", emptyEn) == "Coal Access" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_EmpireBonus_PrehistoricalFoodBonus", emptyEn) == "Prehistorical Food Bonus",
                "HumanizeSimTag offline fallback failed for GameEffect_City*/Settlement*/Territory* or Effect_EmpireBonus_*.");

            // (b) Custom enByKey resolution
            Assert(OfficialEnglishLocalization.HumanizeSimTag("GameEffect_City_Overpopulated", sampleEn) == "Overpopulated City" &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_CityGrowth_Starvation", sampleEn) == "Starving City" &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_Settlement_TradeRoadGain", sampleEn) == "Trade Route City" &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_Territory_BorderBonus", sampleEn) == "Border Territory" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_EmpireBonus_ContainerShip", sampleEn) == "Container Shipping" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_EmpireBonus_Strategic04_CoalAccess", sampleEn) == "Coal Generators",
                "HumanizeSimTag custom enByKey resolution failed for GameEffect_City*/Settlement*/Territory* or Effect_EmpireBonus_*.");

            // (c) Exact preservation of GameEffect_City (empty string) and GameEffect_CityFlags_Capital / Coastal
            Assert(OfficialEnglishLocalization.HumanizeSimTag("GameEffect_City", emptyEn) == string.Empty &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_City", sampleEn) == string.Empty &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_City") == string.Empty &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_CityFlags_Capital", emptyEn) == "Capital City" &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_CityFlags_Capital", sampleEn) == "Capital City" &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_CityFlags_Coastal", emptyEn) == "Coastal City",
                "HumanizeSimTag regressed exact GameEffect_City or GameEffect_CityFlags_Capital/Coastal behavior.");

            // (d) Breakdown label parity after helper deduplication
            Assert(OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("GameEffect_City_Overpopulated", emptyEn) == "Overpopulation Penalty (GameEffect_City_Overpopulated)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("GameEffect_CityFlags_Capital", emptyEn) == "Capital City (GameEffect_CityFlags_Capital)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("GameEffect_City", emptyEn) == "City Base (GameEffect_City)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("GameEffect_Status_Settlement_Victorious", emptyEn) == "Victorious (GameEffect_Status_Settlement_Victorious)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_ContainerShip", sampleEn) == "Container Shipping (Effect_EmpireBonus_ContainerShip)",
                "HumanizeBreakdownModifierLabel parity regressed after extracting shared helpers.");

            // (e) Live AssetBundle checks when installed on host
            bool hasLiveBundle = !string.IsNullOrWhiteSpace(OfficialEnglishLocalization.TryResolveExactEnKey("%GameEffect_Status_Settlement_Victorious"));
            if (hasLiveBundle)
            {
                string liveOverpop = OfficialEnglishLocalization.HumanizeSimTag("GameEffect_City_Overpopulated");
                string liveStarv = OfficialEnglishLocalization.HumanizeSimTag("GameEffect_CityGrowth_Starvation");
                string liveCap = OfficialEnglishLocalization.HumanizeSimTag("GameEffect_CityFlags_Capital");
                Assert(!string.IsNullOrWhiteSpace(liveOverpop) && !liveOverpop.Contains("GameEffect_", StringComparison.OrdinalIgnoreCase) &&
                       !string.IsNullOrWhiteSpace(liveStarv) && !liveStarv.Contains("GameEffect_", StringComparison.OrdinalIgnoreCase) &&
                       !string.IsNullOrWhiteSpace(liveCap) && liveCap.Contains("Capital", StringComparison.OrdinalIgnoreCase) && !liveCap.Contains("GameEffect_", StringComparison.OrdinalIgnoreCase),
                    $"Live AssetBundle HumanizeSimTag failed: overpop='{liveOverpop}', starv='{liveStarv}', cap='{liveCap}'.");
            }
            if (!string.IsNullOrWhiteSpace(OfficialEnglishLocalization.TryResolveExactEnKey("%Effect_EmpireBonus_ContainerShipTitle")))
            {
                Assert(OfficialEnglishLocalization.HumanizeSimTag("Effect_EmpireBonus_ContainerShip") == "Container Shipping",
                    "Live AssetBundle HumanizeSimTag failed for Effect_EmpireBonus_ContainerShip.");
            }
        });

        runTest("DeepR19B-3: Strict line cap (EffectHumanizer.cs <= 980), zero LocalEmpire/EffectMapper, DeepR10B-6 zero forbidden quarter literals, and DeepR9C-1/DeepR15D-2 parity", () =>
        {
            string root = FindRepoRoot();
            string humanizerPath = Path.Combine(root, "src", "HumankindArena.CliHost", "Localization", "EffectHumanizer.cs");
            string testPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "DeepRound19BHumanizeSimTagGameEffectsTests.cs");

            Assert(File.Exists(humanizerPath), "Missing EffectHumanizer.cs.");
            Assert(File.Exists(testPath), "Missing DeepRound19BHumanizeSimTagGameEffectsTests.cs.");

            string[] humanizerLines = File.ReadAllLines(humanizerPath);
            string[] testLines = File.ReadAllLines(testPath);
            Assert(humanizerLines.Length > 0 && humanizerLines.Length <= 980,
                $"EffectHumanizer.cs has {humanizerLines.Length} lines (strict limit <= 980).");
            Assert(testLines.Length > 0 && testLines.Length <= 980,
                $"DeepRound19BHumanizeSimTagGameEffectsTests.cs has {testLines.Length} lines (strict limit <= 980).");

            string humanizerSrc = string.Join("\n", humanizerLines);
            Assert(!humanizerSrc.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !humanizerSrc.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                "EffectHumanizer.cs must contain zero LocalEmpire or EffectMapper references.");

            Assert(!humanizerSrc.Contains("Effect_Extension_Base_CityCenter", StringComparison.Ordinal) &&
                   !humanizerSrc.Contains("Effect_Extension_Base_AdministrativeCenter", StringComparison.Ordinal) &&
                   !humanizerSrc.Contains("Effect_Extension_Base_Military", StringComparison.Ordinal),
                "EffectHumanizer.cs must uphold DeepR10B-6 with zero hardcoded Effect_Extension_Base_* quarter literals.");

            var emptyEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Assert(OfficialEnglishLocalization.HumanizeSimProperty("InstantBattleWonMoralGain", emptyEn) == "InstantBattleWonMoralGain" &&
                   OfficialEnglishLocalization.HumanizeSimProperty("NonFollowerCount", emptyEn) == "NonFollowerCount" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Tag_MajorEmpire_Imperialist", emptyEn) == "Tag_MajorEmpire_Imperialist",
                "DeepR9C-1 / DeepR15D-2 parity regressed on InstantBattleWonMoralGain, NonFollowerCount, or Tag_MajorEmpire_Imperialist.");
        });
    }
}
