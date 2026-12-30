using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound14CCivicsRealEffectsAndReligionTenetClarityTests
{
    public static void Run(ref int passed, ref int failed)
    {
        int p = passed;
        int f = failed;
        Run((name, body) =>
        {
            try
            {
                body();
                p++;
                Console.WriteLine($"[PASS] {name}");
            }
            catch (Exception ex)
            {
                f++;
                Console.WriteLine($"[FAIL] {name}: {ex.Message}");
            }
        });
        passed = p;
        failed = f;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR14C-1: Civic binary cost modifiers (ConstructibleCostModifier_Civics_* & ActionCostModifier_Civics_*) resolve real effects without phantom unreferenced modifiers, while synthetic pure-ideological civics keep Pure Ideological Shift", () =>
        {
            var enMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["%Effect_Extension_Base_Military"] = "Garrison",
                ["%Effect_Extension_Base_PublicOrder"] = "[PublicOrderColored] Commons Quarter",
                ["%Tag_Extension_Religious"] = "Religious District"
            };
            byte[] synth = BuildSyntheticBundle(ms =>
            {
                WriteCostModifier(ms, "ConstructibleCostModifier_Civics_TestEco_Choice01", 0, 1, 0, 500, 4, new[] { "Effect_Extension_Base_Military" }, null);
                WriteCostModifier(ms, "ConstructibleCostModifier_Civics_TestEco_Choice02", 0, 1, 0, 500, 4, new[] { "Effect_Extension_Base_PublicOrder" }, null);
                WriteCostModifier(ms, "ConstructibleCostModifier_Civics_TestRel_Choice02_Part01", 0, 1, 0, 700, 4, new[] { "Tag_Extension_Religious" }, null);
                WriteCostModifier(ms, "ActionCostModifier_Civics_TestLaw_Choice01", 1, 1, 0, 500, 0, null, new[] { 16 });
                WriteCostModifier(ms, "ActionCostModifier_Civics_TestLaw_Choice02_Part01", 1, 1, 0, 500, 0, null, new[] { 0 });
                WriteCostModifier(ms, "ActionCostModifier_Civics_TestLaw_Choice02_Part02", 1, 1, 0, 750, 0, null, new[] { 7 });
                WriteCostModifier(ms, "ActionCostModifier_Civics_TestLaw_Choice02_Orphan", 1, 1, 0, 200, 0, null, new[] { 3 });

                WriteCivicDef(ms, "Civics_TestEco", new[]
                {
                    "Civics_TestEco_Choice01", "SimulationEventEffect_ApplyCostModifier", "CostModifierReference", "ConstructibleCostModifier_Civics_TestEco_Choice01",
                    "Civics_TestEco_Choice02", "ConstructibleCostModifier_Civics_TestEco_Choice02"
                });
                WriteCivicDef(ms, "Civics_TestRel", new[]
                {
                    "Civics_TestRel_Choice01", "Effect_Civics_TestRel_Choice01",
                    "Civics_TestRel_Choice02", "SimulationEventEffect_ApplyCostModifier", "ConstructibleCostModifier_Civics_TestRel_Choice02_Part01"
                });
                WriteCivicDef(ms, "Civics_TestLaw", new[]
                {
                    "Civics_TestLaw_Choice01", "SimulationEventEffect_ApplyCostModifier", "ActionCostModifier_Civics_TestLaw_Choice01",
                    "Civics_TestLaw_Choice02", "ActionCostModifier_Civics_TestLaw_Choice02_Part01", "ActionCostModifier_Civics_TestLaw_Choice02_Part02"
                });
            });

            var parsed = OfficialEnglishLocalization.ParseCivicBinaryEffectsForTest(synth, enMap);
            Assert(parsed.TryGetValue("Effect_Civics_TestEco_Choice01", out string? eco1) && eco1 == "-50% Garrison Industry Cost",
                $"Expected '-50% Garrison Industry Cost', got: '{eco1}'");
            Assert(parsed.TryGetValue("Effect_Civics_TestEco_Choice02", out string? eco2) && eco2 == "-50% Commons Quarter Industry Cost",
                $"Expected '-50% Commons Quarter Industry Cost', got: '{eco2}'");
            Assert(parsed.TryGetValue("Effect_Civics_TestRel_Choice02", out string? rel2) && rel2 == "-30% Religious District Industry Cost",
                $"Expected '-30% Religious District Industry Cost', got: '{rel2}'");
            Assert(parsed.TryGetValue("Effect_Civics_TestLaw_Choice01", out string? law1) && law1 == "-50% Found Outpost Cost",
                $"Expected '-50% Found Outpost Cost', got: '{law1}'");
            Assert(parsed.TryGetValue("Effect_Civics_TestLaw_Choice02", out string? law2) &&
                   law2.Contains("-50% Attach Territory Cost", StringComparison.Ordinal) &&
                   law2.Contains("-25% Absorb City Cost", StringComparison.Ordinal) &&
                   !law2.Contains("Rent Mercenary", StringComparison.Ordinal),
                $"Expected Attach Territory & Absorb City without orphaned Rent Mercenary, got: '{law2}'");

            // Live AssetBundle checks when HUMANKIND AssetBundles are installed
            if (!string.IsNullOrWhiteSpace(OfficialEnglishLocalization.TryResolveExactEnKey("%Civics_Economy01Title")))
            {
                string? pubSec = OfficialEnglishLocalization.ResolveOfficialDescription("Civics_Economy01_Choice01", 400, includeFlavorLore: false);
                string? pubHap = OfficialEnglishLocalization.ResolveOfficialDescription("Civics_Economy01_Choice02", 400, includeFlavorLore: false);
                string? persRites = OfficialEnglishLocalization.ResolveOfficialDescription("Civics_Religion01_Choice02", 400, includeFlavorLore: false);
                string? custLaws = OfficialEnglishLocalization.ResolveOfficialDescription("Civics_Justice01_Choice01", 400, includeFlavorLore: false);
                string? codLaws = OfficialEnglishLocalization.ResolveOfficialDescription("Civics_Justice01_Choice02", 400, includeFlavorLore: false);

                Assert(pubSec != null && pubSec.Contains("-50%", StringComparison.Ordinal) && pubSec.Contains("Garrison", StringComparison.Ordinal),
                    $"Live Public Security must resolve -50% Garrison Industry Cost, got: '{pubSec}'");
                Assert(pubHap != null && pubHap.Contains("-50%", StringComparison.Ordinal) && pubHap.Contains("Commons Quarter", StringComparison.Ordinal),
                    $"Live Public Happiness must resolve -50% Commons Quarter Industry Cost, got: '{pubHap}'");
                Assert(persRites != null && persRites.Contains("-30%", StringComparison.Ordinal) && persRites.Contains("Religious District", StringComparison.Ordinal),
                    $"Live Personal Rites must resolve -30% Religious District Industry Cost, got: '{persRites}'");
                Assert(custLaws != null && custLaws.Contains("-50%", StringComparison.Ordinal) && custLaws.Contains("Found Outpost Cost", StringComparison.Ordinal),
                    $"Live Customary Laws must resolve -50% Found Outpost Cost, got: '{custLaws}'");
                Assert(codLaws != null && codLaws.Contains("-50%", StringComparison.Ordinal) && codLaws.Contains("Attach Territory Cost", StringComparison.Ordinal) &&
                       codLaws.Contains("-25%", StringComparison.Ordinal) && codLaws.Contains("Absorb City Cost", StringComparison.Ordinal),
                    $"Live Codified Laws must resolve -50% Attach Territory Cost & -25% Absorb City Cost, got: '{codLaws}'");

                var realOnlyView = BuildBaseView();
                realOnlyView.CultureAndCivics.Civics = new List<CivicStateDto>
                {
                    MakeCivic("Civics_Economy01", "Fundamental Values", ("Civics_Economy01_Choice01", "Public Security"), ("Civics_Economy01_Choice02", "Public Happiness")),
                    MakeCivic("Civics_Religion01", "Religious Rites", ("Civics_Religion01_Choice01", "Communal Rites"), ("Civics_Religion01_Choice02", "Personal Rites")),
                    MakeCivic("Civics_Justice01", "Legitimacy", ("Civics_Justice01_Choice01", "Customary Laws"), ("Civics_Justice01_Choice02", "Codified Laws"))
                };
                string realPanel = EnginePanelInspector.InspectPanel(realOnlyView, "civics", null);
                Assert(realPanel.Contains("-50% Commons Quarter Industry Cost", StringComparison.Ordinal) &&
                       realPanel.Contains("-30% Religious District Industry Cost", StringComparison.Ordinal) &&
                       realPanel.Contains("-50% Found Outpost Cost", StringComparison.Ordinal) &&
                       realPanel.Contains("-50% Attach Territory Cost", StringComparison.Ordinal) &&
                       !realPanel.Contains("Pure Ideological Shift", StringComparison.Ordinal),
                    $"Real cost-modifier civics must not trigger Pure Ideological Shift legend:\n{realPanel}");

                // Synthetic pure-ideological civic with zero mechanical effects MUST still emit Pure Ideological Shift legend
                realOnlyView.CultureAndCivics.Civics.Add(MakeCivic("Civics_SyntheticPure", "Synthetic Pure", ("Civics_SyntheticPure_Choice01", "Pure Principle")));
                string withPurePanel = EnginePanelInspector.InspectPanel(realOnlyView, "civics", null);
                Assert(withPurePanel.Contains("Pure Ideological Shift", StringComparison.Ordinal),
                    $"Synthetic choice with zero real effects must still display Pure Ideological Shift legend:\n{withPurePanel}");
            }
        });

        runTest("DeepR14C-2: Civic binary UnlockConstructible (Academic Artists -> Academy of Arts) & AddSynergyToAllSettlements (Criminal Slaves -> Farmers/Makers Quarter synergies) resolve real effects", () =>
        {
            var enMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["%ConstructibleInfrastructure_TestArt_01Title"] = "Test Academy ",
                ["%Effect_Extension_Base_Food"] = "[FoodColored] Farmers Quarter",
                ["%Effect_Extension_Base_Industry"] = "[IndustryColored] Makers Quarter",
                ["%Effect_Extension_Base_PublicOrder"] = "[PublicOrderColored] Commons Quarter",
                ["%Tag_Extension_Urban"] = "District"
            };
            byte[] synth = BuildSyntheticBundle(ms =>
            {
                WriteSimDescriptor(ms, "Effect_Infrastructure_TestArt_Synergy01", new[] { "Neighbours" }, new[] { "Tag_Extension_Urban" }, "CultureProduced", 0, 2000);
                WriteSimDescriptor(ms, "Effect_Civics_TestSlaves_Synergy01", new[] { "Neighbours" }, new[] { "Effect_Extension_Base_PublicOrder" }, "FoodProduced", 0, 5000);
                WriteSimDescriptor(ms, "Effect_Civics_TestSlaves_Synergy02", new[] { "Neighbours" }, new[] { "Effect_Extension_Base_PublicOrder" }, "IndustryProduced", 0, 5000);

                WriteSynergyDef(ms, "Civics_TestSlaves_Synergy01", new[] { "Effect_Extension_Base_Food" }, new[] { "Effect_Civics_TestSlaves_Synergy01" });
                WriteSynergyDef(ms, "Civics_TestSlavesTypo_Synergy02", new[] { "Effect_Extension_Base_Industry" }, new[] { "Effect_Civics_TestSlaves_Synergy02" });

                WriteCivicDef(ms, "Civics_TestCulture", new[]
                {
                    "Civics_TestCulture_Choice01", "SimulationEventEffect_UnlockConstructible", "ConstructibleReferences", "Infrastructure_TestArt_01"
                });
                WriteCivicDef(ms, "Civics_TestSlaves", new[]
                {
                    "Civics_TestSlaves_Choice01", "SimulationEventEffect_AddSynergyToAllSettlements",
                    "SynergyReference", "Civics_TestSlaves_Synergy01",
                    "SynergyReference", "Civics_TestSlavesTypo_Synergy02"
                });
            });

            var parsed = OfficialEnglishLocalization.ParseCivicBinaryEffectsForTest(synth, enMap);
            Assert(parsed.TryGetValue("Effect_Civics_TestCulture_Choice01", out string? artFx) &&
                   artFx.Contains("Unlocks constructible: Test Academy (`Infrastructure_TestArt_01`)", StringComparison.Ordinal) &&
                   artFx.Contains("+2 Influence on Neighbours (District)", StringComparison.Ordinal),
                $"Synthetic UnlockConstructible failed: '{artFx}'");
            Assert(parsed.TryGetValue("Effect_Civics_TestSlaves_Choice01", out string? slaveFx) &&
                   slaveFx.Contains("Synergy on Farmers Quarter: +5 Food on Neighbours (Commons Quarter)", StringComparison.Ordinal) &&
                   slaveFx.Contains("Synergy on Makers Quarter: +5 Industry on Neighbours (Commons Quarter)", StringComparison.Ordinal),
                $"Synthetic AddSynergyToAllSettlements failed: '{slaveFx}'");

            if (!string.IsNullOrWhiteSpace(OfficialEnglishLocalization.TryResolveExactEnKey("%Civics_Culture02Title")))
            {
                string? acad = OfficialEnglishLocalization.ResolveOfficialDescription("Civics_Culture02_Choice01", 600, includeFlavorLore: false);
                string? indep = OfficialEnglishLocalization.ResolveOfficialDescription("Civics_Culture02_Choice02", 600, includeFlavorLore: false);
                string? slaves = OfficialEnglishLocalization.ResolveOfficialDescription("Civics_Society01_Choice01", 600, includeFlavorLore: false);

                Assert(acad != null && acad.Contains("Unlocks constructible: Academy of Arts (`Infrastructure_PublicOrder_Family06_01`)", StringComparison.Ordinal),
                    $"Live Academic Artists must unlock Academy of Arts, got: '{acad}'");
                Assert(indep != null && indep.Contains("Unlocks constructible: Artist's Studio (`Infrastructure_PublicOrder_Family06_02`)", StringComparison.Ordinal),
                    $"Live Independent Artists must unlock Artist's Studio, got: '{indep}'");
                Assert(slaves != null &&
                       slaves.Contains("Synergy on Farmers Quarter: +5 Food on Neighbours (Commons Quarter)", StringComparison.Ordinal) &&
                       slaves.Contains("Synergy on Makers Quarter: +5 Industry on Neighbours (Commons Quarter)", StringComparison.Ordinal),
                    $"Live Criminal Slaves must resolve both Farmers & Makers Quarter synergies, got: '{slaves}'");

                var panelView = BuildBaseView();
                panelView.CultureAndCivics.Civics = new List<CivicStateDto>
                {
                    MakeCivic("Civics_Culture02", "Artistic Ownership", ("Civics_Culture02_Choice01", "Academic Artists"), ("Civics_Culture02_Choice02", "Independent Artists")),
                    MakeCivic("Civics_Society01", "Slaves", ("Civics_Society01_Choice01", "Criminal Slaves"), ("Civics_Society01_Choice02", "War Slaves"))
                };
                string civPanel = EnginePanelInspector.InspectPanel(panelView, "civics", null);
                Assert(civPanel.Contains("Unlocks constructible: Academy of Arts (`Infrastructure_PublicOrder_Family06_01`)", StringComparison.Ordinal) &&
                       civPanel.Contains("Synergy on Farmers Quarter: +5 Food on Neighbours (Commons Quarter)", StringComparison.Ordinal) &&
                       civPanel.Contains("Synergy on Makers Quarter: +5 Industry on Neighbours (Commons Quarter)", StringComparison.Ordinal) &&
                       !civPanel.Contains("Pure Ideological Shift", StringComparison.Ordinal),
                    $"Civics panel must show real Academic Artists & Criminal Slaves effects without Pure Ideological Shift:\n{civPanel}");
            }
        });

        runTest("DeepR14C-3: EffectHumanizer cleans EmpireDioceses/* religion paths, InstantOtherEmpireRetreatedMoralGain, Effect_Exploitation_Forest, Effect_Extension_Base_Military, and Tag_Extension_Religious", () =>
        {
            var emptyEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var sampleEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["%InstantOtherEmpireRetreatedMoralGain"] = "[Morale] War Support when opponent retreats from Battle",
                ["%Effect_Exploitation_Forest"] = "Forest",
                ["%Effect_Extension_Base_Military"] = "Garrison",
                ["%Tag_Extension_Religious"] = "Religious District"
            };

            string adminPath = OfficialEnglishLocalization.HumanizeSimPath(new[] { "EmpireDioceses", "Dioceses", "InfluencedTerritories", "AdministrativeDistrict" });
            string unitPath = OfficialEnglishLocalization.HumanizeSimPath(new[] { "EmpireDioceses", "Dioceses", "InfluencedTerritories", "Armies", "Units" });
            string distPath = OfficialEnglishLocalization.HumanizeSimPath(new[] { "EmpireDioceses", "Dioceses", "InfluencedTerritories", "Districts" });
            string customPath = OfficialEnglishLocalization.HumanizeSimPath(new[] { "EmpireDioceses", "Dioceses", "InfluencedTerritories", "HolyMonument" });

            Assert(adminPath == "Administrative Districts in Territories following this Religion" &&
                   !adminPath.Contains("EmpireDioceses", StringComparison.Ordinal) &&
                   unitPath == "Units in Territories following this Religion" &&
                   distPath == "matching Districts in Territories following this Religion" &&
                   customPath == "Holy Monument in Territories following this Religion",
                $"EmpireDioceses path humanization mismatch: admin='{adminPath}', unit='{unitPath}', dist='{distPath}', custom='{customPath}'");

            string retreatOffline = OfficialEnglishLocalization.HumanizeSimProperty("InstantOtherEmpireRetreatedMoralGain", emptyEn);
            string retreatOnline = OfficialEnglishLocalization.HumanizeSimProperty("InstantOtherEmpireRetreatedMoralGain", sampleEn);
            Assert(retreatOffline.Contains("War Support", StringComparison.Ordinal) && retreatOffline.Contains("retreat", StringComparison.OrdinalIgnoreCase) &&
                   !retreatOffline.Contains("InstantOtherEmpireRetreatedMoralGain", StringComparison.Ordinal) &&
                   retreatOnline == "War Support when opponent retreats from Battle",
                $"InstantOtherEmpireRetreatedMoralGain humanization mismatch: offline='{retreatOffline}', online='{retreatOnline}'");

            string forestOffline = OfficialEnglishLocalization.HumanizeSimTag("Effect_Exploitation_Forest", emptyEn);
            string forestOnline = OfficialEnglishLocalization.HumanizeSimTag("Effect_Exploitation_Forest", sampleEn);
            Assert(forestOffline == "Forest Exploitation" && forestOnline == "Forest Exploitation",
                $"Effect_Exploitation_Forest humanization mismatch: offline='{forestOffline}', online='{forestOnline}'");

            Assert(OfficialEnglishLocalization.HumanizeCostTarget("Effect_Extension_Base_Military", emptyEn) == "Garrison" &&
                   OfficialEnglishLocalization.HumanizeCostTarget("Effect_Extension_Base_Military", sampleEn) == "Garrison" &&
                   OfficialEnglishLocalization.HumanizeCostTarget("Tag_Extension_Religious", emptyEn) == "Religious District" &&
                   OfficialEnglishLocalization.HumanizeCostTarget("Tag_Extension_Religious", sampleEn) == "Religious District" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_Extension_Base_Military", sampleEn) == "Garrison" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Tag_Extension_Religious", emptyEn) == "Religious District" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Tag_Extension_Religious", sampleEn) == "Religious District",
                "Effect_Extension_Base_Military -> Garrison and Tag_Extension_Religious -> Religious District humanization failed.");

            if (!string.IsNullOrWhiteSpace(OfficialEnglishLocalization.TryResolveExactEnKey("%ReligionTenet_Tier1_Tenet04Title")))
            {
                string? t101 = OfficialEnglishLocalization.ResolveOfficialDescription("ReligionTenet_Tier1_Tenet01", 600, includeFlavorLore: false);
                string? t104 = OfficialEnglishLocalization.ResolveOfficialDescription("ReligionTenet_Tier1_Tenet04", 600, includeFlavorLore: false);
                Assert(t101 != null && !t101.Contains("EmpireDioceses/", StringComparison.Ordinal) &&
                       t101.Contains("Administrative Districts in Territories following this Religion", StringComparison.Ordinal),
                    $"Live ReligionTenet_Tier1_Tenet01 leaked raw EmpireDioceses path: '{t101}'");
                Assert(t104 != null && !t104.Contains("InstantOtherEmpireRetreatedMoralGain", StringComparison.Ordinal) &&
                       !t104.Contains("EmpireDioceses/", StringComparison.Ordinal) &&
                       t104.Contains("War Support", StringComparison.Ordinal),
                    $"Live ReligionTenet_Tier1_Tenet04 leaked raw property/path: '{t104}'");
            }
        });

        runTest("DeepR14C-4: V065FollowupRenderFacts clarifies PoolTenetsRemaining=6/6 and GlobalPoolRemaining=8 (Your Tier slot: ALREADY FILLED) while keeping null vs 0 fail-closed", () =>
        {
            var view = BuildBaseView();
            view.Religion = new ReligionCompleteState
            {
                StateReligionIndex = 0,
                StateReligionName = "Sun Faith",
                StateReligionHolySiteCount = 2,
                StateReligionHolySiteCap = 3,
                EmpireDioceseCount = 2,
                FollowersCount = 32,
                KnownReligions = new List<ReligionSummaryDto>
                {
                    new()
                    {
                        ReligionIndex = 0,
                        Name = "Sun Faith",
                        FounderEmpireIndex = 0,
                        LeaderEmpireIndex = 0,
                        Tier = 1,
                        FollowersCount = 32,
                        HolySitesCount = 2,
                        AdoptedTenetNames = new List<string> { "ReligionTenet_Tier0_Tenet01", "ReligionTenet_Tier1_Tenet01" }
                    }
                },
                TenetTiers = new List<TenetTierInfoDto>
                {
                    new() { TierIndex = 0, TierDefinitionName = "Tier0", FollowersThreshold = 0, NumberOfTenets = 2, NumberOfRemainingTenets = 0, CanChoose = false, FailureFlags = "TenetTierUnavailable" },
                    new() { TierIndex = 1, TierDefinitionName = "Tier1", FollowersThreshold = 25, NumberOfTenets = 8, NumberOfRemainingTenets = 8, CanChoose = false, FailureFlags = "TenetTierUnavailable" },
                    new() { TierIndex = 2, TierDefinitionName = "Tier2", FollowersThreshold = 45, NumberOfTenets = 6, NumberOfRemainingTenets = 6, CanChoose = false, FailureFlags = "NotEnoughFollowers" },
                    new() { TierIndex = 3, TierDefinitionName = "Tier3", FollowersThreshold = 80, NumberOfTenets = null, NumberOfRemainingTenets = null, CanChoose = false, FailureFlags = "TenetTierUnavailable" }
                },
                Tenets = new List<TenetDto>
                {
                    new() { DefinitionName = "ReligionTenet_Tier1_Tenet01", LocalizedName = "Tenet 1", TierIndex = 1, OwnerReligionIndex = 0, IsAvailable = false },
                    new() { DefinitionName = "ReligionTenet_Tier2_Tenet01", LocalizedName = "Tenet 2", TierIndex = 2, OwnerReligionIndex = -1, IsAvailable = true }
                }
            };

            string nextLine = InvokeFormatNextTenetTierPanelLine(view.Religion);
            string progressJoined = string.Join("\n", InvokeBuildReligionProgressLines(view.Religion));
            Assert(nextLine.Contains("PoolTenetsRemaining=6/6", StringComparison.Ordinal) &&
                   !nextLine.Contains("Remaining=6,OfTotal=6", StringComparison.Ordinal) &&
                   progressJoined.Contains("PoolTenetsRemaining=6/6", StringComparison.Ordinal),
                $"Next tier summary must clarify PoolTenetsRemaining=6/6.\nNextLine: {nextLine}\nProgress: {progressJoined}");

            string tier1Detail = InvokeFormatTenetTierPanelDetail(view.Religion, 1);
            string tier2Detail = InvokeFormatTenetTierPanelDetail(view.Religion, 2);
            string tier0Detail = InvokeFormatTenetTierPanelDetail(view.Religion, 0);
            string tier3Detail = InvokeFormatTenetTierPanelDetail(view.Religion, 3);

            Assert(tier1Detail.Contains("GlobalPoolRemaining=`8` (Your Tier slot: ALREADY FILLED)", StringComparison.Ordinal) &&
                   !tier1Detail.Contains("RemainingTenets=", StringComparison.Ordinal),
                $"Filled Tier 1 detail must clarify GlobalPoolRemaining=`8` (Your Tier slot: ALREADY FILLED). Got: {tier1Detail}");
            Assert(tier2Detail.Contains("GlobalPoolRemaining=`6`", StringComparison.Ordinal) &&
                   !tier2Detail.Contains("ALREADY FILLED", StringComparison.Ordinal),
                $"Unfilled Tier 2 detail must show GlobalPoolRemaining=`6` without ALREADY FILLED. Got: {tier2Detail}");
            Assert(tier0Detail.Contains("GlobalPoolRemaining=`0` (Your Tier slot: ALREADY FILLED)", StringComparison.Ordinal),
                $"Native 0 remaining tenets must be preserved explicitly. Got: {tier0Detail}");
            Assert(!tier3Detail.Contains("GlobalPoolRemaining=", StringComparison.Ordinal),
                $"Null NumberOfRemainingTenets must stay omitted (fail-closed). Got: {tier3Detail}");

            string relPanel = EnginePanelInspector.InspectPanel(view, "religion", null);
            Assert(relPanel.Contains("PoolTenetsRemaining=6/6", StringComparison.Ordinal) &&
                   relPanel.Contains("GlobalPoolRemaining=`8` (Your Tier slot: ALREADY FILLED)", StringComparison.Ordinal),
                $"Full religion panel must render PoolTenetsRemaining=6/6 and GlobalPoolRemaining=`8` (Your Tier slot: ALREADY FILLED):\n{relPanel}");
        });

        runTest("DeepR14C-5: Source contracts enforce zero hardcoded civic effect tables, zero LocalEmpire/EffectMapper, EffectHumanizer dynamic quarter contract, and strict line caps", () =>
        {
            string root = FindRepoRoot();
            string civicParserCode = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Localization", "AssetBundleParser.Civics.cs"));
            foreach (string forbidden in new[] { "Public Happiness", "Academic Artists", "Criminal Slaves", "Personal Rites", "Customary Laws", "Codified Laws", "Academy of Arts" })
            {
                Assert(!civicParserCode.Contains(forbidden, StringComparison.OrdinalIgnoreCase),
                    $"AssetBundleParser.Civics.cs must be 100% data-driven with zero hardcoded civic name '{forbidden}'.");
            }

            string humanizerCode = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Localization", "EffectHumanizer.cs"));
            Assert(!humanizerCode.Contains("Effect_Extension_Base_CityCenter", StringComparison.Ordinal) &&
                   !humanizerCode.Contains("Effect_Extension_Base_AdministrativeCenter", StringComparison.Ordinal) &&
                   !humanizerCode.Contains("Effect_Extension_Base_Military", StringComparison.Ordinal),
                "EffectHumanizer.cs must resolve base district tags dynamically via enByKey with zero hardcoded quarter table.");

            (string RelPath, int MaxLines, bool CheckForbidden)[] owned =
            {
                ("src/HumankindArena.CliHost/Localization/AssetBundleParser.cs", 980, true),
                ("src/HumankindArena.CliHost/Localization/AssetBundleParser.Civics.cs", 400, true),
                ("src/HumankindArena.CliHost/Localization/EffectHumanizer.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.cs", 975, true),
                ("src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.Effects.cs", 400, true),
                ("src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.cs", 975, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound14CCivicsRealEffectsAndReligionTenetClarityTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkForbidden) in owned)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Owned file missing: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Owned file {relPath} has {lines.Length} lines (strict cap <= {maxLines}).");
                if (checkForbidden)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.Ordinal) &&
                           !raw.Contains("EffectMapper", StringComparison.Ordinal),
                        $"Owned file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }
        });
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static MethodInfo GetFollowupMethod(string name) =>
        typeof(EnginePanelInspector).Assembly
            .GetType("HumankindArena.CliHost.V065FollowupRenderFacts", throwOnError: true)!
            .GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new MissingMethodException($"V065FollowupRenderFacts.{name} not found.");

    private static string InvokeFormatNextTenetTierPanelLine(ReligionCompleteState? rel) =>
        (string)GetFollowupMethod("FormatNextTenetTierPanelLine").Invoke(null, new object?[] { rel })!;

    private static List<string> InvokeBuildReligionProgressLines(ReligionCompleteState? rel) =>
        (List<string>)GetFollowupMethod("BuildReligionProgressLines").Invoke(null, new object?[] { rel })!;

    private static string InvokeFormatTenetTierPanelDetail(ReligionCompleteState? rel, int tierIndex) =>
        (string)GetFollowupMethod("FormatTenetTierPanelDetail").Invoke(null, new object?[] { rel, tierIndex })!;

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

    private static EmpireCompleteHumanView BuildBaseView() =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r14c",
                LoadId = "load-r14c",
                SandboxFrame = 1000,
                Turn = 147,
                WorldWidth = 76,
                WorldHeight = 40,
                WorldWrap = true,
                EmpireIndex = 0,
                EmpireName = "Turks",
                NumberOfMajorEmpires = 4,
                IsAlive = true
            },
            Economy = new EconomyAndResourcesState
            {
                InfluenceStock = 2500f,
                InfluenceStockExact = 2500m,
                InfluenceNet = 40f,
                TotalCitiesPopulation = 20
            },
            CultureAndCivics = new CultureAndCivicsState
            {
                EnactCivicInfluenceCost = 120f,
                EnactCivicInfluenceCostExact = 120m,
                CanAffordEnactCivic = true
            }
        };

    private static CivicStateDto MakeCivic(string defName, string title, params (string Name, string Title)[] choices) =>
        new()
        {
            DefinitionName = defName,
            LocalizedName = title,
            Status = "Available",
            CanEnactNow = true,
            IsReversible = true,
            Choices = choices.Select((ch, i) => new CivicChoiceDto
            {
                ChoiceIndex = i,
                Name = ch.Name,
                LocalizedName = ch.Title,
                ShiftAxis = "Order",
                LocalizedShiftAxis = "Order",
                ShiftDelta = i == 0 ? 3 : -3,
                IdeologicalShift = i == 0 ? "Order +3" : "Order -3"
            }).ToList()
        };

    private static byte[] BuildSyntheticBundle(Action<MemoryStream> populate)
    {
        using var ms = new MemoryStream();
        ms.Write(new byte[48], 0, 48); // header offset >= 32 for CostModifier scanner
        populate(ms);
        ms.Write(new byte[64], 0, 64); // trailing padding
        return ms.ToArray();
    }

    private static void WriteInt(MemoryStream ms, int value) =>
        ms.Write(BitConverter.GetBytes(value), 0, 4);

    private static void WriteAscii(MemoryStream ms, string s)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(s);
        WriteInt(ms, bytes.Length);
        ms.Write(bytes, 0, bytes.Length);
        int pad = ((bytes.Length + 3) & ~3) - bytes.Length;
        for (int i = 0; i < pad; i++) ms.WriteByte(0);
    }

    private static void WriteIntArray(MemoryStream ms, int[] arr)
    {
        WriteInt(ms, arr.Length);
        foreach (int v in arr) WriteInt(ms, v);
    }

    private static void WriteCostModifier(
        MemoryStream ms,
        string modName,
        int costType,
        int opType,
        int modType,
        int rawVal,
        int targetType,
        string[]? targets,
        int[]? actTypes)
    {
        WriteAscii(ms, modName);
        WriteInt(ms, costType);
        WriteInt(ms, opType);
        WriteInt(ms, modType);
        WriteInt(ms, rawVal);
        WriteAscii(ms, string.Empty); // CostModifierRpn
        WriteInt(ms, 0); // ApplyIfCostZero
        WriteInt(ms, 1); // CanBeCumulated
        WriteAscii(ms, string.Empty); // SpecificLocalization
        WriteInt(ms, 0); // IsObsolete
        if (actTypes != null)
        {
            WriteIntArray(ms, actTypes);
        }
        else
        {
            WriteInt(ms, targetType);
            string[] list = targets ?? Array.Empty<string>();
            WriteInt(ms, list.Length);
            foreach (string t in list) WriteAscii(ms, t);
        }
    }

    private static void WriteSimDescriptor(
        MemoryStream ms,
        string name,
        string[] pathSegs,
        string[] filterTags,
        string targetProp,
        int op,
        int fixedVal)
    {
        WriteAscii(ms, name);
        WriteInt(ms, 1); // effCount
        WriteInt(ms, 0); // ApplyEffectOnSource
        WriteInt(ms, pathSegs.Length);
        foreach (string seg in pathSegs) WriteAscii(ms, seg);
        WriteInt(ms, filterTags.Length);
        foreach (string tag in filterTags)
        {
            WriteInt(ms, 0); // PathIndex
            WriteAscii(ms, string.Empty);
            WriteInt(ms, 0); // inv == 0
            WriteAscii(ms, tag);
        }
        WriteAscii(ms, string.Empty); // specificTargetType
        WriteInt(ms, 1); // propEffCount
        WriteAscii(ms, string.Empty); // Note
        WriteAscii(ms, targetProp);
        WriteInt(ms, op);
        WriteIntArray(ms, Array.Empty<int>()); // RpnOperationStack
        WriteIntArray(ms, new[] { fixedVal }); // ConstantStack
        WriteInt(ms, 0); // localNameCnt
        WriteAscii(ms, "District_SynergyB");
        WriteAscii(ms, "Amplitude.Mercury.Simulation.District, Amplitude.Mercury.Firstpass");
    }

    private static void WriteSynergyDef(MemoryStream ms, string synName, string[] sourceTags, string[] descriptorNames)
    {
        WriteAscii(ms, synName);
        WriteInt(ms, sourceTags.Length);
        foreach (string t in sourceTags) WriteAscii(ms, t);
        WriteInt(ms, descriptorNames.Length);
        foreach (string d in descriptorNames) WriteAscii(ms, d);
    }

    private static void WriteCivicDef(MemoryStream ms, string civicName, string[] u16Tokens)
    {
        string payload = "Choices\0" + string.Join("\0", u16Tokens) + "\0";
        byte[] blob = Encoding.Unicode.GetBytes(payload);
        if (blob.Length < 80)
        {
            Array.Resize(ref blob, 80);
        }
        WriteAscii(ms, civicName);
        WriteInt(ms, 0); // format
        WriteInt(ms, blob.Length);
        ms.Write(blob, 0, blob.Length);
        int pad = ((blob.Length + 3) & ~3) - blob.Length;
        for (int i = 0; i < pad; i++) ms.WriteByte(0);
    }
}
