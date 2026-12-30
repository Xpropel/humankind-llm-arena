using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator;

public static class DeepRound20DResidualCivicSimTagsTests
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
        runTest("DeepR20D-1: HumanizeSimTag resolves Effect_UnitAbility_* and Tag_Settlement_* (custom enByKey, offline fallback, synthetic civic descriptors, and live AssetBundle) while preserving Effect_Unit_* and Tag_Diocese_*", () =>
        {
            var emptyEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var sampleEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["%UnitAbility_MilitiaTitle"] = "City Militia",
                ["%Effect_UnitAbility_ShockCavalryTitle"] = "Shock Charge",
                ["%Effect_UnitAbility_CanBeLostAtSea"] = "Coastal Navigator",
                ["%Tag_Settlement_NotOnOriginalContinent"] = "Cities founded on a Foreign Continent",
                ["%Tag_Settlement_OverseasColonyTitle"] = "Overseas Colony",
                ["%Tag_Diocese_StateReligion"] = "Official State Faith"
            };

            // (a) Custom enByKey resolution (%UnitAbility_*Title, %{s}Title, %{s}; %Tag_Settlement_*Title, %Tag_Settlement_*)
            Assert(OfficialEnglishLocalization.HumanizeSimTag("Effect_UnitAbility_Militia", sampleEn) == "City Militia" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_UnitAbility_ShockCavalry", sampleEn) == "Shock Charge" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_UnitAbility_CanBeLostAtSea", sampleEn) == "Coastal Navigator" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Tag_Settlement_NotOnOriginalContinent", sampleEn) == "Cities founded on a Foreign Continent" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Tag_Settlement_OverseasColony", sampleEn) == "Overseas Colony",
                "HumanizeSimTag custom enByKey resolution failed for Effect_UnitAbility_* or Tag_Settlement_*.");

            // (b) Offline SplitPascalCase fallback (zero raw Effect_UnitAbility_* / Tag_Settlement_* leaks)
            string offlineMilitia = OfficialEnglishLocalization.HumanizeSimTag("Effect_UnitAbility_Militia", emptyEn);
            string offlineCharge = OfficialEnglishLocalization.HumanizeSimTag("Effect_UnitAbility_HeavyCharge", emptyEn);
            string offlineForeign = OfficialEnglishLocalization.HumanizeSimTag("Tag_Settlement_NotOnOriginalContinent", emptyEn);
            string offlineGrowing = OfficialEnglishLocalization.HumanizeSimTag("Tag_Settlement_Growing", emptyEn);
            Assert(offlineMilitia == "Militia" &&
                   offlineCharge == "Heavy Charge" &&
                   offlineForeign == "Not On Original Continent" &&
                   offlineGrowing == "Growing" &&
                   !offlineMilitia.Contains("Effect_UnitAbility_", StringComparison.OrdinalIgnoreCase) &&
                   !offlineForeign.Contains("Tag_Settlement_", StringComparison.OrdinalIgnoreCase),
                $"Offline fallback mismatch: militia='{offlineMilitia}', charge='{offlineCharge}', foreign='{offlineForeign}', growing='{offlineGrowing}'.");

            // (c) Preservation of existing Effect_Unit_*, Effect_UnitPrototype_*, and Tag_Diocese_* handling
            Assert(OfficialEnglishLocalization.HumanizeSimTag("Effect_Unit_HasRangedAttack", emptyEn) == "Ranged Attack Units" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_UnitPrototype_NavalTransport", emptyEn) == "Naval Transport Units" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Tag_Diocese_StateReligion", emptyEn) == "State Religion" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Tag_Diocese_StateReligion", sampleEn) == "Official State Faith",
                "Existing Effect_Unit_* / Effect_UnitPrototype_* / Tag_Diocese_* tag humanization regressed.");

            // (d) Synthetic T366 civic descriptors (Republic Militia + Naturalized Colonies Foreign Continent)
            byte[] militiaCivicBytes = BuildSimDescriptorBytes(
                "Effect_Civics_MilitiaTagTest",
                "Amplitude.Mercury.Simulation.MajorEmpire, Amplitude.Mercury.Firstpass",
                new[]
                {
                    new SimEffect(
                        new[] { "Units" },
                        new[] { new SimFilter(0, 0, "Effect_UnitAbility_Militia") },
                        new[] { new SimProp("", "CombatStrength", 0, new[] { 2000 }, Array.Empty<string>()) })
                });
            var militiaCustom = OfficialEnglishLocalization.ParseSimulationDescriptorsForTest(militiaCivicBytes, sampleEn);
            var militiaOffline = OfficialEnglishLocalization.ParseSimulationDescriptorsForTest(militiaCivicBytes, emptyEn);
            Assert(militiaCustom.TryGetValue("Effect_Civics_MilitiaTagTest", out string? mcFx) &&
                   mcFx != null &&
                   mcFx.Contains("+2 CombatStrength on Units (City Militia)", StringComparison.Ordinal) &&
                   !mcFx.Contains("Effect_UnitAbility_Militia", StringComparison.OrdinalIgnoreCase),
                $"Custom-bundle Militia civic leaked raw tag or formatted wrongly: '{mcFx}'");
            Assert(militiaOffline.TryGetValue("Effect_Civics_MilitiaTagTest", out string? moFx) &&
                   moFx != null &&
                   moFx.Contains("+2 CombatStrength on Units (Militia)", StringComparison.Ordinal) &&
                   !moFx.Contains("Effect_UnitAbility_Militia", StringComparison.OrdinalIgnoreCase),
                $"Offline Militia civic leaked raw tag or formatted wrongly: '{moFx}'");

            byte[] foreignCivicBytes = BuildSimDescriptorBytes(
                "Effect_Civics_ForeignContinentTest",
                "Amplitude.Mercury.Simulation.MajorEmpire, Amplitude.Mercury.Firstpass",
                new[]
                {
                    new SimEffect(
                        new[] { "Cities" },
                        new[] { new SimFilter(0, 0, "Tag_Settlement_NotOnOriginalContinent") },
                        new[] { new SimProp("", "PublicOrderProduced", 0, new[] { 10000 }, Array.Empty<string>()) })
                });
            var foreignCustom = OfficialEnglishLocalization.ParseSimulationDescriptorsForTest(foreignCivicBytes, sampleEn);
            var foreignOffline = OfficialEnglishLocalization.ParseSimulationDescriptorsForTest(foreignCivicBytes, emptyEn);
            Assert(foreignCustom.TryGetValue("Effect_Civics_ForeignContinentTest", out string? fcFx) &&
                   fcFx != null &&
                   fcFx.Contains("+10 Stability on Cities (Cities founded on a Foreign Continent)", StringComparison.Ordinal) &&
                   !fcFx.Contains("Tag_Settlement_NotOnOriginalContinent", StringComparison.OrdinalIgnoreCase),
                $"Custom-bundle Foreign Continent civic leaked raw tag: '{fcFx}'");
            Assert(foreignOffline.TryGetValue("Effect_Civics_ForeignContinentTest", out string? foFx) &&
                   foFx != null &&
                   foFx.Contains("+10 Stability on Cities (Not On Original Continent)", StringComparison.Ordinal) &&
                   !foFx.Contains("Tag_Settlement_NotOnOriginalContinent", StringComparison.OrdinalIgnoreCase),
                $"Offline Foreign Continent civic leaked raw tag: '{foFx}'");

            // (e) Live AssetBundle verification when installed on host
            bool hasLiveBundle = !string.IsNullOrWhiteSpace(OfficialEnglishLocalization.TryResolveExactEnKey("%Effect_UnitAbility_Militia"));
            if (hasLiveBundle)
            {
                string liveMilitia = OfficialEnglishLocalization.HumanizeSimTag("Effect_UnitAbility_Militia");
                string liveCoastal = OfficialEnglishLocalization.HumanizeSimTag("Effect_UnitAbility_CanBeLostAtSea");
                string liveForeign = OfficialEnglishLocalization.HumanizeSimTag("Tag_Settlement_NotOnOriginalContinent");
                Assert(liveMilitia == "Militia" &&
                       liveCoastal == "Coastal Navigator" &&
                       liveForeign == "Cities founded on a Foreign Continent",
                    $"Live AssetBundle mismatch: militia='{liveMilitia}', coastal='{liveCoastal}', foreign='{liveForeign}'.");

                string? liveRepublic = OfficialEnglishLocalization.ResolveOfficialDescription("Civics_Government03_Choice02", 400, includeFlavorLore: false);
                string? liveColonies = OfficialEnglishLocalization.ResolveOfficialDescription("Civics_Society02_Choice02", 400, includeFlavorLore: false);
                Assert(!string.IsNullOrWhiteSpace(liveRepublic) &&
                       liveRepublic.Contains("Militia", StringComparison.Ordinal) &&
                       !liveRepublic.Contains("Effect_UnitAbility_", StringComparison.OrdinalIgnoreCase),
                    $"Live Civics_Government03_Choice02 leaked raw Effect_UnitAbility_ tag: '{liveRepublic}'");
                Assert(!string.IsNullOrWhiteSpace(liveColonies) &&
                       liveColonies.Contains("Cities founded on a Foreign Continent", StringComparison.Ordinal) &&
                       !liveColonies.Contains("Tag_Settlement_", StringComparison.OrdinalIgnoreCase),
                    $"Live Civics_Society02_Choice02 leaked raw Tag_Settlement_ tag: '{liveColonies}'");
            }
        });

        runTest("DeepR20D-2: HumanizeSimTag resolves non-Base Effect_Extension_* (Effect_Extension_HolySite) and Effect_LegacyTrait_* (Effect_LegacyTrait_Era4_VenetianRepublic -> Silver Tongues) across live bundle, custom enByKey, and offline fallback while preserving Effect_Extension_Base_*", () =>
        {
            var emptyEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var sampleEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["%Effect_Extension_HolySite"] = "[FaithColored] Holy Site",
                ["%ConstructibleExtension_HolySite_BuddhismTitle"] = "Golden Pagoda",
                ["%Extension_CustomPlazaTitle"] = "Grand Plaza",
                ["%Effect_Extension_Base_Food"] = "[FoodColored] Farmers Quarter",
                ["%Extension_Base_IndustryTitle"] = " on Cities",
                ["%Effect_LegacyTrait_CustomEmpireTitle"] = "Imperial Charter",
                ["%LegacyTrait_Era4_VenetianRepublicTitle"] = "Silver Tongues"
            };

            // (a) Custom enByKey resolution (%{s}, %Constructible{ext}Title, %{ext}Title; %{s}Title, %{ext}Title)
            Assert(OfficialEnglishLocalization.HumanizeSimTag("Effect_Extension_HolySite", sampleEn) == "Holy Site" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_Extension_HolySite_Buddhism", sampleEn) == "Golden Pagoda" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_Extension_CustomPlaza", sampleEn) == "Grand Plaza" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_LegacyTrait_CustomEmpire", sampleEn) == "Imperial Charter" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_LegacyTrait_Era4_VenetianRepublic", sampleEn) == "Silver Tongues",
                "HumanizeSimTag custom enByKey resolution failed for non-Base Effect_Extension_* or Effect_LegacyTrait_*.");

            // (b) Effect_Extension_Base_* preservation (dynamic lookup + rejecting 'on ' fragment + existing offline fallback)
            Assert(OfficialEnglishLocalization.HumanizeSimTag("Effect_Extension_Base_Food", sampleEn) == "Farmers Quarter" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_Extension_Base_Industry", sampleEn) == "Industry" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_Extension_Base_Food", emptyEn) == "Food",
                "HumanizeSimTag regressed Effect_Extension_Base_* dynamic lookup or offline behavior.");

            // (c) Offline SplitPascalCase fallback (zero raw Effect_Extension_* / Effect_LegacyTrait_* leaks)
            string offlineHoly = OfficialEnglishLocalization.HumanizeSimTag("Effect_Extension_HolySite", emptyEn);
            string offlineVenice = OfficialEnglishLocalization.HumanizeSimTag("Effect_LegacyTrait_Era4_VenetianRepublic", emptyEn);
            Assert(offlineHoly == "Holy Site" &&
                   offlineVenice == "Era 4 Venetian Republic" &&
                   !offlineHoly.Contains("Effect_Extension_", StringComparison.OrdinalIgnoreCase) &&
                   !offlineVenice.Contains("Effect_LegacyTrait_", StringComparison.OrdinalIgnoreCase),
                $"Offline fallback mismatch: holy='{offlineHoly}', venice='{offlineVenice}'.");

            // (d) End-to-end synthetic descriptor parsing for Effect_Extension_HolySite and Effect_LegacyTrait_Era4_VenetianRepublic
            byte[] synthBytes = BuildSimDescriptorBytes(
                "Effect_Civics_HolySiteAndVeniceTest",
                "Amplitude.Mercury.Simulation.MajorEmpire, Amplitude.Mercury.Firstpass",
                new[]
                {
                    new SimEffect(
                        new[] { "Settlement", "Districts" },
                        new[] { new SimFilter(1, 0, "Effect_Extension_HolySite") },
                        new[] { new SimProp("", "FaithProduced", 0, new[] { 5000 }, Array.Empty<string>()) }),
                    new SimEffect(
                        Array.Empty<string>(),
                        new[] { new SimFilter(0, 0, "Effect_LegacyTrait_Era4_VenetianRepublic") },
                        new[] { new SimProp("", "MoneyProduced", 0, new[] { 4000 }, Array.Empty<string>()) })
                });
            var parsedCustom = OfficialEnglishLocalization.ParseSimulationDescriptorsForTest(synthBytes, sampleEn);
            var parsedOffline = OfficialEnglishLocalization.ParseSimulationDescriptorsForTest(synthBytes, emptyEn);
            Assert(parsedCustom.TryGetValue("Effect_Civics_HolySiteAndVeniceTest", out string? customFx) &&
                   customFx != null &&
                   customFx.Contains("+5 Faith on each matching District in this City (Holy Site)", StringComparison.Ordinal) &&
                   customFx.Contains("+4 Money (Silver Tongues)", StringComparison.Ordinal) &&
                   !customFx.Contains("Effect_Extension_HolySite", StringComparison.OrdinalIgnoreCase) &&
                   !customFx.Contains("Effect_LegacyTrait_Era4_VenetianRepublic", StringComparison.OrdinalIgnoreCase),
                $"Custom-bundle HolySite/Venice descriptor leaked raw tag or formatted wrongly: '{customFx}'");
            Assert(parsedOffline.TryGetValue("Effect_Civics_HolySiteAndVeniceTest", out string? offlineFx) &&
                   offlineFx != null &&
                   offlineFx.Contains("+5 Faith on each matching District in this City (Holy Site)", StringComparison.Ordinal) &&
                   offlineFx.Contains("+4 Money (Era 4 Venetian Republic)", StringComparison.Ordinal) &&
                   !offlineFx.Contains("Effect_Extension_HolySite", StringComparison.OrdinalIgnoreCase) &&
                   !offlineFx.Contains("Effect_LegacyTrait_Era4_VenetianRepublic", StringComparison.OrdinalIgnoreCase),
                $"Offline HolySite/Venice descriptor leaked raw tag or formatted wrongly: '{offlineFx}'");

            // (e) Live AssetBundle verification when installed on host
            bool hasLiveBundle = !string.IsNullOrWhiteSpace(OfficialEnglishLocalization.TryResolveExactEnKey("%LegacyTrait_Era4_VenetianRepublicTitle"));
            if (hasLiveBundle)
            {
                string liveHoly = OfficialEnglishLocalization.HumanizeSimTag("Effect_Extension_HolySite");
                string liveBotteghe = OfficialEnglishLocalization.HumanizeSimTag("Effect_Extension_Era4_VenetianRepublic");
                string livePagoda = OfficialEnglishLocalization.HumanizeSimTag("Effect_Extension_HolySite_Buddhism");
                string liveVenice = OfficialEnglishLocalization.HumanizeSimTag("Effect_LegacyTrait_Era4_VenetianRepublic");
                string liveSumer = OfficialEnglishLocalization.HumanizeSimTag("Effect_LegacyTrait_Era1_Sumer");
                string liveGhana = OfficialEnglishLocalization.HumanizeSimTag("Effect_LegacyTrait_Era3_GhanaEmpire");
                Assert(liveHoly == "Holy Site" &&
                       liveBotteghe == "Botteghe di Artisti" &&
                       livePagoda == "Golden Pagoda" &&
                       liveVenice == "Silver Tongues" &&
                       liveSumer == "Learned Addition" &&
                       liveGhana == "Life of Luxury",
                    $"Live AssetBundle mismatch: holy='{liveHoly}', botteghe='{liveBotteghe}', pagoda='{livePagoda}', venice='{liveVenice}', sumer='{liveSumer}', ghana='{liveGhana}'.");
            }
        });

        runTest("DeepR20D-3: Strict line cap (EffectHumanizer.cs <= 980), zero LocalEmpire/EffectMapper, DeepR10B-6 zero forbidden quarter literals, and DeepR9C-1/DeepR15D-2 parity", () =>
        {
            string root = FindRepoRoot();
            string humanizerPath = Path.Combine(root, "src", "HumankindArena.CliHost", "Localization", "EffectHumanizer.cs");
            string testPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "DeepRound20DResidualCivicSimTagsTests.cs");

            Assert(File.Exists(humanizerPath), "Missing EffectHumanizer.cs.");
            Assert(File.Exists(testPath), "Missing DeepRound20DResidualCivicSimTagsTests.cs.");

            string[] humanizerLines = File.ReadAllLines(humanizerPath);
            string[] testLines = File.ReadAllLines(testPath);
            Assert(humanizerLines.Length > 0 && humanizerLines.Length <= 980,
                $"EffectHumanizer.cs has {humanizerLines.Length} lines (strict limit <= 980).");
            Assert(testLines.Length > 0 && testLines.Length <= 980,
                $"DeepRound20DResidualCivicSimTagsTests.cs has {testLines.Length} lines (strict limit <= 980).");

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
                   OfficialEnglishLocalization.HumanizeSimTag("Tag_MajorEmpire_Imperialist", emptyEn) == "Tag_MajorEmpire_Imperialist" &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_City", emptyEn) == string.Empty &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_CityFlags_Capital", emptyEn) == "Capital City",
                "DeepR9C-1 / DeepR15D-2 parity regressed on InstantBattleWonMoralGain, NonFollowerCount, Tag_MajorEmpire_Imperialist, GameEffect_City, or GameEffect_CityFlags_Capital.");
        });
    }
}
