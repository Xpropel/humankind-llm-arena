using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound10BEffectHygieneAndCatalogMarkupTests
{
    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR10B-1: AI-internal LeaderPriority properties (LeaderPriority, LandLeaderPriority, TransportLeaderPriority) are filtered from unit descriptors while combat/stealth stats stay intact", () =>
        {
            Assert(OfficialEnglishLocalization.IsNonPlayerInternalSimProperty("LeaderPriority") &&
                   OfficialEnglishLocalization.IsNonPlayerInternalSimProperty("LandLeaderPriority") &&
                   OfficialEnglishLocalization.IsNonPlayerInternalSimProperty("TransportLeaderPriority") &&
                   !OfficialEnglishLocalization.IsNonPlayerInternalSimProperty("BaseStrength") &&
                   !OfficialEnglishLocalization.IsNonPlayerInternalSimProperty("StealthMax"),
                "IsNonPlayerInternalSimProperty must match all *LeaderPriority properties and keep gameplay stats.");

            byte[] synth = BuildSimDescriptorBytes(
                "Effect_AirUnit_Era6_Turkey_StealthyOperativeMissiles",
                "Amplitude.Mercury.Simulation.Unit, Amplitude.Mercury.Firstpass",
                new[]
                {
                    new SimEffect(
                        Array.Empty<string>(),
                        Array.Empty<SimFilter>(),
                        new[]
                        {
                            new SimProp("", "LeaderPriority", 0, new[] { 7501000 }, Array.Empty<string>()),
                            new SimProp("", "LandLeaderPriority", 0, new[] { 500000 }, Array.Empty<string>()),
                            new SimProp("", "TransportLeaderPriority", 0, new[] { 200000 }, Array.Empty<string>()),
                            new SimProp("", "BaseStrength", 0, new[] { 73000 }, Array.Empty<string>()),
                            new SimProp("", "AttackRange", 0, new[] { 30000 }, Array.Empty<string>()),
                            new SimProp("", "StealthMax", 0, new[] { 20000 }, Array.Empty<string>()),
                            new SimProp("", "StealthRegen", 0, new[] { 4000 }, Array.Empty<string>())
                        })
                });

            var parsed = OfficialEnglishLocalization.ParseSimulationDescriptorsForTest(synth);
            Assert(parsed.TryGetValue("Effect_AirUnit_Era6_Turkey_StealthyOperativeMissiles", out string? fx) && !string.IsNullOrWhiteSpace(fx),
                "Synthetic unit descriptor failed to parse.");
            Assert(!fx!.Contains("LeaderPriority", StringComparison.OrdinalIgnoreCase) &&
                   !fx.Contains("7501", StringComparison.Ordinal) &&
                   fx.Contains("+73 BaseStrength", StringComparison.Ordinal) &&
                   fx.Contains("+30 AttackRange", StringComparison.Ordinal) &&
                   fx.Contains("+20 StealthMax", StringComparison.Ordinal) &&
                   fx.Contains("+4 StealthRegen", StringComparison.Ordinal),
                $"LeaderPriority leaked or combat stats dropped in synthetic parse: '{fx}'");

            string? liveDesc = OfficialEnglishLocalization.ResolveOfficialDescription("AirUnit_Era6_Turkey_StealthyOperativeMissiles", 500, includeFlavorLore: false);
            if (!string.IsNullOrWhiteSpace(liveDesc) && liveDesc.Contains("BaseStrength", StringComparison.Ordinal))
            {
                Assert(!liveDesc.Contains("LeaderPriority", StringComparison.OrdinalIgnoreCase) &&
                       !liveDesc.Contains("7501", StringComparison.Ordinal) &&
                       liveDesc.Contains("+73 BaseStrength", StringComparison.Ordinal) &&
                       liveDesc.Contains("+30 AttackRange", StringComparison.Ordinal) &&
                       liveDesc.Contains("+20 StealthMax", StringComparison.Ordinal) &&
                       liveDesc.Contains("+4 StealthRegen", StringComparison.Ordinal),
                    $"Live AssetBundle descriptor for StealthyOperativeMissiles leaked LeaderPriority or lost stats: '{liveDesc}'");
            }
        });

        runTest("DeepR10B-2: Operation.Max(0) non-negative floor clamp (Airport 0 TradeUpkeep) is suppressed while non-zero Operation.Max(6) and Operation.Min(7) format cleanly as min/max", () =>
        {
            Assert(OfficialEnglishLocalization.FormatSimOperationValue(6, 0f) == null &&
                   OfficialEnglishLocalization.FormatSimOperationValue(6, 5f) == "min 5" &&
                   OfficialEnglishLocalization.FormatSimOperationValue(7, 100f) == "max 100" &&
                   OfficialEnglishLocalization.FormatSimOperationValue(4, -1f) == "-100%",
                "FormatSimOperationValue must suppress Max(0) and format non-zero Max/Min as min/max.");

            byte[] airportBytes = BuildSimDescriptorBytes(
                "Effect_Extension_Base_Airport",
                "Amplitude.Mercury.Simulation.District, Amplitude.Mercury.Firstpass",
                new[]
                {
                    new SimEffect(
                        Array.Empty<string>(),
                        Array.Empty<SimFilter>(),
                        new[] { new SimProp("", "PollutionNet", 0, new[] { 15000 }, Array.Empty<string>()) }),
                    new SimEffect(
                        new[] { "Territory", "TradeNodes" },
                        Array.Empty<SimFilter>(),
                        new[]
                        {
                            new SimProp("", "TradeUpkeep", 4, new[] { -1000 }, Array.Empty<string>()),
                            new SimProp("", "TradeUpkeep", 6, new[] { 0 }, Array.Empty<string>()),
                            new SimProp("", "FloorSample", 6, new[] { 10000 }, Array.Empty<string>()),
                            new SimProp("", "CapSample", 7, new[] { 80000 }, Array.Empty<string>())
                        })
                });

            var parsed = OfficialEnglishLocalization.ParseSimulationDescriptorsForTest(airportBytes);
            Assert(parsed.TryGetValue("Effect_Extension_Base_Airport", out string? fx) && !string.IsNullOrWhiteSpace(fx),
                "Synthetic Airport descriptor failed to parse.");
            Assert(fx!.Contains("+15 Pollution/t", StringComparison.Ordinal) &&
                   fx.Contains("-100% TradeUpkeep on Territory/TradeNodes", StringComparison.Ordinal) &&
                   !fx.Contains("0 TradeUpkeep", StringComparison.Ordinal) &&
                   fx.Contains("min 10 FloorSample on Territory/TradeNodes", StringComparison.Ordinal) &&
                   fx.Contains("max 80 CapSample on Territory/TradeNodes", StringComparison.Ordinal),
                $"Airport Operation.Max/Min formatting mismatch: '{fx}'");

            string? liveAirport = OfficialEnglishLocalization.ResolveOfficialDescription("Extension_Base_Airport", 500, includeFlavorLore: false);
            if (!string.IsNullOrWhiteSpace(liveAirport) && liveAirport.Contains("TradeUpkeep", StringComparison.Ordinal))
            {
                Assert(liveAirport.Contains("-100% TradeUpkeep", StringComparison.Ordinal) &&
                       !liveAirport.Contains("0 TradeUpkeep", StringComparison.Ordinal),
                    $"Live Airport description still leaks 0 TradeUpkeep: '{liveAirport}'");
            }
        });

        runTest("DeepR10B-3: Privatized Industries (Civics_Economy06_Choice02) suppresses duplicate GameEffect_City, maps Settlements/Districts/Settlement, and resolves Effect_Extension_Base_* dynamically via enByKey", () =>
        {
            var titleKeyMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["%Extension_Base_FoodTitle"] = "Farmers Quarter",
                ["%Extension_Base_IndustryTitle"] = "Makers Quarter"
            };
            var realBundleKeyMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["%Effect_Extension_Base_Food"] = "[FoodColored] Farmers Quarter",
                ["%Effect_Extension_Base_Industry"] = "[IndustryColored] Makers Quarter",
                ["%Extension_Base_IndustryTitle"] = " on Cities"
            };

            Assert(OfficialEnglishLocalization.HumanizeSimPath(new[] { "Settlements", "Districts", "Settlement" }) == "each matching District in each City" &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_City", titleKeyMap) == string.Empty &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_Extension_Base_Food", titleKeyMap) == "Farmers Quarter" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_Extension_Base_Food", realBundleKeyMap) == "Farmers Quarter" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_Extension_Base_Industry", realBundleKeyMap) == "Makers Quarter",
                "HumanizeSimPath/HumanizeSimTag must suppress GameEffect_City and resolve base districts dynamically via enByKey.");

            byte[] civicBytes = BuildSimDescriptorBytes(
                "Effect_Civics_Economy06_Choice02",
                "Amplitude.Mercury.Simulation.MajorEmpire, Amplitude.Mercury.Firstpass",
                new[]
                {
                    new SimEffect(
                        new[] { "Settlements", "Districts", "Settlement" },
                        new[]
                        {
                            new SimFilter(0, 0, "GameEffect_City"),
                            new SimFilter(2, 0, "GameEffect_City"),
                            new SimFilter(1, 0, "Effect_Extension_Base_Food")
                        },
                        new[] { new SimProp("", "MoneyWorkplaceNumberOfSlots", 0, new[] { 1000 }, Array.Empty<string>()) })
                });

            foreach (var map in new[] { titleKeyMap, realBundleKeyMap })
            {
                var parsed = OfficialEnglishLocalization.ParseSimulationDescriptorsForTest(civicBytes, map);
                Assert(parsed.TryGetValue("Effect_Civics_Economy06_Choice02", out string? fx) && !string.IsNullOrWhiteSpace(fx),
                    "Synthetic Privatized Industries descriptor failed to parse.");
                Assert(!fx!.Contains("GameEffect_City", StringComparison.OrdinalIgnoreCase) &&
                       !fx.Contains("Settlements/Districts/Settlement", StringComparison.Ordinal) &&
                       fx.Contains("on each matching District in each City (Farmers Quarter)", StringComparison.Ordinal),
                    $"Privatized Industries leaked raw tag/path or missed Farmers Quarter: '{fx}'");
            }

            string? liveCivic = OfficialEnglishLocalization.ResolveOfficialDescription("Civics_Economy06_Choice02", 500, includeFlavorLore: false);
            if (!string.IsNullOrWhiteSpace(liveCivic) && liveCivic.Contains("Money Workplace Slot", StringComparison.Ordinal))
            {
                Assert(!liveCivic.Contains("GameEffect_City", StringComparison.OrdinalIgnoreCase) &&
                       !liveCivic.Contains("Settlements/Districts/Settlement", StringComparison.Ordinal) &&
                       liveCivic.Contains("Farmers Quarter", StringComparison.Ordinal),
                    $"Live Privatized Industries still has raw tags or missing Farmers Quarter: '{liveCivic}'");
            }
        });

        runTest("DeepR10B-4: Commons Quarter case-insensitive clause deduplication prevents duplicate Neighbours/neighbours Stability synergy without splitting parentheticals", () =>
        {
            string deduped = OfficialEnglishLocalization.DeduplicateSimEffectParts(new[]
            {
                "+2 Influence",
                "+5 Stability on Neighbours (Farmers Quarter), +5 Stability on Neighbours (Makers Quarter), +5 Stability on Neighbours (Research Quarter), +5 Stability on Neighbours (Market Quarter)",
                "+5 Stability on neighbours (Farmers Quarter)"
            });

            Assert(CountCaseInsensitive(deduped, "Farmers Quarter") == 1 &&
                   deduped.Contains("+2 Influence", StringComparison.Ordinal) &&
                   deduped.Contains("+5 Stability on Neighbours (Makers Quarter)", StringComparison.Ordinal) &&
                   deduped.Contains("+5 Stability on Neighbours (Research Quarter)", StringComparison.Ordinal) &&
                   deduped.Contains("+5 Stability on Neighbours (Market Quarter)", StringComparison.Ordinal),
                $"Commons Quarter clause deduplication failed: '{deduped}'");

            string semiAndParen = OfficialEnglishLocalization.DeduplicateSimEffectParts(new[]
            {
                "+5 Stability on Neighbours (Food); +5 Stability on neighbours (Food)",
                "+1 Money (TagA, TagB); +1 Money (taga, tagb)"
            });
            Assert(semiAndParen == "+5 Stability on Neighbours (Food); +1 Money (TagA, TagB)",
                $"DeduplicateSimEffectParts must dedupe semicolon clauses case-insensitively and preserve commas inside parens. Got: '{semiAndParen}'");

            string? liveCommons = OfficialEnglishLocalization.ResolveOfficialDescription("Extension_Base_PublicOrder", 500, includeFlavorLore: false);
            if (!string.IsNullOrWhiteSpace(liveCommons) && liveCommons.Contains("Farmers Quarter", StringComparison.OrdinalIgnoreCase))
            {
                Assert(CountCaseInsensitive(liveCommons, "Farmers Quarter") == 1 &&
                       liveCommons.Contains("Influence", StringComparison.OrdinalIgnoreCase) &&
                       liveCommons.Contains("Stability", StringComparison.OrdinalIgnoreCase),
                    $"Live Commons Quarter still double-prints Stability-on-Farmers-Quarter: '{liveCommons}'");
            }
        });

        runTest("DeepR10B-5: FormatNativeLine and EngineGain strip raw [ScienceColored]/[Pollution]/[PublicOrderColored]/<c=...> tags and emit zero nested backticks", () =>
        {
            var nativeLines = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "<c=44AAFF>+164 [ScienceColored]</c>", BaseValueCode = 0, GainExact = 163.824m, Gain = 163.824f },
                new() { Label = "+82 [Pollution]", BaseValueCode = 0, GainExact = 82m, Gain = 82f },
                new() { Label = "+5 [PublicOrderColored]", BaseValueCode = 0, GainExact = 5m, Gain = 5f }
            };

            string singleNative = EnginePanelInspector.FormatNativeLine(nativeLines[0]);
            Assert(singleNative == "+164 Science: `+163.824`" &&
                   !singleNative.Contains("[ScienceColored]", StringComparison.Ordinal) &&
                   !singleNative.Contains("<c=", StringComparison.Ordinal),
                $"FormatNativeLine failed markup cleanup: '{singleNative}'");

            string compact = EnginePanelInspector.FormatCompactImmediateGains(nativeLines);
            Assert(compact == "+164 Science (+163.824), +82 Pollution (+82), +5 Stability (+5)" &&
                   !compact.Contains('`'),
                $"FormatCompactImmediateGains leaked markup or inner backticks: '{compact}'");

            string tag = EnginePanelInspector.FormatImmediateCityGainsTag(nativeLines, showNoGainWhenEmpty: true);
            Assert(tag == " | **EngineGain=`+164 Science (+163.824), +82 Pollution (+82), +5 Stability (+5)`**" &&
                   tag.Count(c => c == '`') == 2 &&
                   !tag.Contains("[ScienceColored]", StringComparison.Ordinal) &&
                   !tag.Contains("[Pollution]", StringComparison.Ordinal) &&
                   !tag.Contains("[PublicOrderColored]", StringComparison.Ordinal),
                $"FormatImmediateCityGainsTag emitted nested backticks or raw markup: '{tag}'");

            var view = BuildMinimalCityView();
            view.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Infrastructure_Science_Family03_04",
                    LocalizedName = "Tech Park",
                    Category = "Infrastructure",
                    IsAvailable = true,
                    FailureFlags = "None",
                    ProductionCost = 1800f,
                    BuyoutWithMoneyCost = 5400f,
                    ImmediateCityGainsAvailable = true,
                    ImmediateCityGainLines = nativeLines
                }
            };
            string infraPanel = EnginePanelInspector.InspectPanel(view, "cities", "818:infra");
            string infraCompact = EnginePanelInspector.InspectPanel(view, "cities", "818:infra:compact");
            foreach (string rendered in new[] { infraPanel, infraCompact })
            {
                Assert(rendered.Contains("EngineGain=`+164 Science (+163.824), +82 Pollution (+82), +5 Stability (+5)`", StringComparison.Ordinal) &&
                       !rendered.Contains("[ScienceColored]", StringComparison.Ordinal) &&
                       !rendered.Contains("[Pollution]", StringComparison.Ordinal) &&
                       !rendered.Contains("[PublicOrderColored]", StringComparison.Ordinal),
                    $"Cities infra panel leaked raw EngineGain markup or nested backticks:\n{rendered}");
            }
        });

        runTest("DeepR10B-6: SettlementDynamics renders CrisisProgressionDelayExact & BadEventProbabilityMultiplierExact (0 vs null), unifies active-loss vs deadband starvation warnings, and enforces strict line caps", () =>
        {
            var view = BuildMinimalCityView();
            var city = view.Settlements[0];

            // (a) Non-zero native CrisisProgressionDelayExact & BadEventProbabilityMultiplierExact
            city.LiveMeasures = new SettlementLiveMeasuresDto
            {
                PublicOrderNegativeTrend = -5f,
                CrisisProgressionDelayExact = 5m,
                BadEventProbabilityMultiplierExact = 1.25m,
                Growth = new CityGrowthDto { Stock = 15m, Limit = 100m, Net = -3m, Gain = 0m, Loss = 0m, GainOrLoss = 0m }
            };
            city.GrowthNet = -3f;
            city.GrowthStock = 15f;
            city.GrowthLimit = 100f;

            string fullDeadband = EnginePanelInspector.InspectPanel(view, "cities", "818");
            string summaryDeadband = EnginePanelInspector.InspectPanel(view, "cities", "summary");
            string workforceDeadband = EnginePanelInspector.InspectPanel(view, "cities", "818:workforce");
            var manuals = new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"));
            var (promptDeadband, _) = TurnPromptAssembler.Assemble(view, manuals);

            Assert(fullDeadband.Contains("CrisisSpawnDelay=5t", StringComparison.Ordinal) &&
                   fullDeadband.Contains("BadEventOdds×=1.25", StringComparison.Ordinal),
                $"SettlementDynamics must render native CrisisSpawnDelay and BadEventOdds×:\n{fullDeadband}");

            Assert(fullDeadband.Contains("FOOD DEFICIT (GrowthLoss=0: mild deficit below starvation curve — stock flat, no pop loss)", StringComparison.Ordinal) &&
                   !fullDeadband.Contains("STARVING / LOSING POP", StringComparison.Ordinal) &&
                   summaryDeadband.Contains("FOOD DEFICIT (GrowthLoss=0: mild deficit below starvation curve — stock flat, no pop loss)", StringComparison.Ordinal) &&
                   !summaryDeadband.Contains("STARVING / LOSING POP", StringComparison.Ordinal) &&
                   promptDeadband.Contains("FOOD DEFICIT (GrowthLoss=0: mild deficit below starvation curve — stock flat, no pop loss)", StringComparison.Ordinal) &&
                   !promptDeadband.Contains("STARVING / LOSING POP", StringComparison.Ordinal) &&
                   workforceDeadband.Contains("Food Deficit (GrowthLoss=0: no pop loss)", StringComparison.Ordinal) &&
                   !workforceDeadband.Contains("Starvation Crisis", StringComparison.Ordinal),
                $"Zero-loss food-deficit curve (GrowthNet<0, GrowthLoss==0) must never be mislabeled as STARVING / Starvation Crisis.\nPanel:\n{fullDeadband}\nWorkforce:\n{workforceDeadband}");

            // (b) Exact native 0m values stay distinct from null, and active GrowthLoss < 0 emits STARVING / Starvation Crisis consistently
            city.LiveMeasures.CrisisProgressionDelayExact = 0m;
            city.LiveMeasures.BadEventProbabilityMultiplierExact = 0m;
            city.LiveMeasures.Growth = new CityGrowthDto { Stock = 15m, Limit = 100m, Net = -12m, Gain = 0m, Loss = -12m, GainOrLoss = -12m };
            city.GrowthNet = -12f;

            string fullStarving = EnginePanelInspector.InspectPanel(view, "cities", "818");
            string summaryStarving = EnginePanelInspector.InspectPanel(view, "cities", "summary");
            string workforceStarving = EnginePanelInspector.InspectPanel(view, "cities", "818:workforce");
            var (promptStarving, _) = TurnPromptAssembler.Assemble(view, manuals);

            Assert(fullStarving.Contains("CrisisSpawnDelay=0t", StringComparison.Ordinal) &&
                   fullStarving.Contains("BadEventOdds×=0", StringComparison.Ordinal) &&
                   fullStarving.Contains("STARVING / LOSING POP", StringComparison.Ordinal) &&
                   summaryStarving.Contains("STARVING / LOSING POP", StringComparison.Ordinal) &&
                   promptStarving.Contains("STARVING / LOSING POP", StringComparison.Ordinal) &&
                   workforceStarving.Contains("Starvation Crisis Note", StringComparison.Ordinal),
                $"Exact 0m measures and active population loss (GrowthLoss<0) must render consistently.\nPanel:\n{fullStarving}\nWorkforce:\n{workforceStarving}");

            // (c) Null CrisisProgressionDelayExact & BadEventProbabilityMultiplierExact emit nothing
            city.LiveMeasures.CrisisProgressionDelayExact = null;
            city.LiveMeasures.BadEventProbabilityMultiplierExact = null;
            string fullNull = EnginePanelInspector.InspectPanel(view, "cities", "818");
            Assert(!fullNull.Contains("CrisisSpawnDelay=", StringComparison.Ordinal) &&
                   !fullNull.Contains("BadEventOdds×=", StringComparison.Ordinal),
                $"Null CrisisProgressionDelayExact/BadEventProbabilityMultiplierExact must never fabricate defaults:\n{fullNull}");

            // (d) Source hygiene & strict line-cap contract across all Round 10B files
            string root = FindRepoRoot();
            string humanizerSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Localization/EffectHumanizer.cs"));
            Assert(!humanizerSrc.Contains("Effect_Extension_Base_CityCenter", StringComparison.Ordinal) &&
                   !humanizerSrc.Contains("Effect_Extension_Base_AdministrativeCenter", StringComparison.Ordinal) &&
                   !humanizerSrc.Contains("Effect_Extension_Base_Military", StringComparison.Ordinal),
                "EffectHumanizer.cs must resolve Effect_Extension_Base_* dynamically via enByKey with zero hardcoded English quarter table.");

            foreach (var (relPath, cap) in new[]
                     {
                         ("src/HumankindArena.CliHost/Localization/AssetBundleParser.cs", 980),
                         ("src/HumankindArena.CliHost/Localization/EffectHumanizer.cs", 980),
                         ("src/HumankindArena.CliHost/Localization/LocalizationCore.cs", 980),
                         ("src/HumankindArena.CliHost/Panels/SettlementDynamics.cs", 980),
                         ("src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs", 975),
                         ("src/HumankindArena.CliHost/Panels/SettlementPanels.cs", 970),
                         ("src/HumankindArena.CliHost/Prompts/Sections/SettlementPromptSection.cs", 980),
                         ("src/HumankindArena.Orchestrator/Tests/DeepRound10BEffectHygieneAndCatalogMarkupTests.cs", 980)
                     })
            {
                string fullPath = Path.Combine(root, relPath);
                Assert(File.Exists(fullPath), $"Missing Round 10B file: {relPath}");
                int lines = File.ReadAllLines(fullPath).Length;
                Assert(lines > 0 && lines <= cap, $"{relPath} exceeds line cap {cap} ({lines} lines).");
            }
        });
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static int CountCaseInsensitive(string haystack, string needle) =>
        Regex.Matches(haystack, Regex.Escape(needle), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Count;

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena repo root from test BaseDirectory.");
    }

    private sealed record SimFilter(int PathIdx, int Inv, string Elem);
    private sealed record SimProp(string Note, string TargetProp, int Op, int[] Consts, string[] Locals);
    private sealed record SimEffect(string[] Path, SimFilter[] Filters, SimProp[] Props);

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

        bw.Write(0); // 4-byte prefix so searchFrom=4 sees length prefix at offset 4
        WriteAlignedString(descriptorName);
        bw.Write(effects.Count);
        foreach (var eff in effects)
        {
            bw.Write(0); // ApplyEffectOnSource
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
            WriteAlignedString(string.Empty); // specificTargetType
            bw.Write(eff.Props.Length);
            foreach (var pr in eff.Props)
            {
                WriteAlignedString(pr.Note);
                WriteAlignedString(pr.TargetProp);
                bw.Write(pr.Op);
                WriteIntArray(Array.Empty<int>()); // RpnOperationStack
                WriteIntArray(pr.Consts);
                bw.Write(pr.Locals.Length);
                foreach (string lp in pr.Locals) WriteAlignedString(lp);
            }
        }
        WriteAlignedString("Category");
        WriteAlignedString(startingType);
        bw.Write(new byte[64]); // trailing margin for parser loop condition
        return ms.ToArray();
    }

    private static EmpireCompleteHumanView BuildMinimalCityView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            Turn = 356,
            WorldWidth = 76,
            WorldHeight = 43,
            WorldWrap = true,
            EmpireIndex = 0,
            EmpireName = "Babylonians",
            IsAlive = true,
            BridgeVersion = "0.6.17"
        },
        EraAndCulture = new EraAndCultureState
        {
            CurrentEraIndex = 6,
            CurrentFactionName = "Civilization_Era6_Turkey",
            CurrentFactionLocalizedName = "Turks",
            EraStarsEarned = 10,
            EraStarsRequired = 14
        },
        Economy = new EconomyAndResourcesState
        {
            MoneyStock = 5000f,
            MoneyNet = 250f,
            InfluenceStock = 2000f,
            InfluenceNet = 100f,
            ResearchNet = 400f,
            CityCap = 8,
            CityCountingTowardCap = 1
        },
        Settlements = new List<SettlementCompleteState>
        {
            new()
            {
                SettlementGuid = 818UL,
                Name = "Assur",
                Status = "City",
                IsCapital = true,
                IsAbleToProduce = true,
                Column = 20,
                Row = 15,
                MainTerritoryIndex = 3,
                AttachedTerritoryIndices = new List<int> { 3 },
                Population = 20f,
                PopulationLimit = 25f,
                GrowthStock = 15f,
                GrowthLimit = 100f,
                GrowthNet = 5f,
                FoodProduced = 45f,
                PopulationConsumption = 40f,
                StabilityCurrent = 75f,
                StabilityTarget = 75f,
                CurrentPublicOrderState = "Settled",
                TargetPublicOrderState = "Settled",
                PopulationAssignmentPolicyName = "Balanced",
                WorkplacePriorityOrder = new List<string> { "Industry", "Food", "Money", "Science" },
                Yields = new FimsDto { Food = 45f, Industry = 400f, Money = 150f, Science = 300f },
                Workplaces = new List<WorkplaceSlotDto>
                {
                    new() { WorkplaceType = "Food", AssignedPopulation = 5f, MaxSlots = 8f, GainPerPopulation = 10f },
                    new() { WorkplaceType = "Industry", AssignedPopulation = 8f, MaxSlots = 8f, GainPerPopulation = 10f },
                    new() { WorkplaceType = "Money", AssignedPopulation = 4f, MaxSlots = 5f, GainPerPopulation = 10f },
                    new() { WorkplaceType = "Science", AssignedPopulation = 3f, MaxSlots = 4f, GainPerPopulation = 10f }
                }
            }
        }
    };
}
