using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class DeepRound18DZeroHardcodingPurge3Tests
{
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

    private static void WriteLenPrefixedAscii(MemoryStream ms, string value)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(value);
        ms.Write(BitConverter.GetBytes(bytes.Length));
        ms.Write(bytes);
        int pad = ((bytes.Length + 3) & ~3) - bytes.Length;
        for (int i = 0; i < pad; i++)
            ms.WriteByte(0);
    }

    private static EmpireCompleteHumanView BuildBaseView(string bridgeVersion = "0.6.17", int eraIndex = 1)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = bridgeVersion,
                GameId = "game-r18d",
                LoadId = "load-r18d",
                SandboxFrame = 1800,
                Turn = 24,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                EmpireIndex = 0,
                EmpireName = "Babylonians",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                OwnFame = 500f,
                OwnFameExact = 500m,
                FameLeaderboardEnabled = true,
                OwnFameRank = 1
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = eraIndex,
                CurrentFactionName = eraIndex == 0 ? "Tribe" : "Civilization_Era1_Babylon",
                CurrentFactionLocalizedName = eraIndex == 0 ? "Neolithic Tribe" : "Babylonians",
                EraStarsEarned = 2,
                EraStarsRequired = 7
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 300f,
                MoneyNet = 25f,
                InfluenceStock = 2500f,
                InfluenceNet = 40f,
                ResearchNet = 30f,
                CityCap = 3,
                CityCountingTowardCap = 1
            },
            Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 801UL,
                    Name = "Babylon",
                    Status = "City",
                    IsCapital = true,
                    IsAbleToProduce = true,
                    Column = 20,
                    Row = 15,
                    MainTerritoryIndex = 3,
                    AttachedTerritoryIndices = new List<int> { 3 },
                    Population = 6,
                    PopulationLimit = 12,
                    Yields = new FimsDto { Food = 30f, Industry = 25f, Money = 15f, Science = 20f }
                }
            }
        };
    }

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = passed;
        int localFailed = failed;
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
        passed = localPassed;
        failed = localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR18D-1: Purges ParseWonderEraBaseCosts/WonderBaseIndustryCostByEra, accepts Era 7+ deed techs, resolves cost/scope quarters dynamically from enByKey, and prioritizes generic tenet description keys", () =>
        {
            string root = FindRepoRoot();
            string parserSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Localization", "AssetBundleParser.cs"));
            string locSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Localization", "LocalizationCore.cs"));

            Assert(!parserSrc.Contains("ParseWonderEraBaseCosts", StringComparison.Ordinal) &&
                   !parserSrc.Contains("WonderBaseIndustryCostByEra", StringComparison.Ordinal) &&
                   !locSrc.Contains("WonderBaseIndustryCostByEra", StringComparison.Ordinal),
                "Dead ParseWonderEraBaseCosts scanner and WonderBaseIndustryCostByEra property must be fully removed.");

            MethodInfo? removedScanner = typeof(OfficialEnglishLocalization).GetMethod(
                "ParseWonderEraBaseCosts",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            Assert(removedScanner == null, "ParseWonderEraBaseCosts reflection lookup must return null.");

            // Era-count-agnostic Technology_Era\d+_\d+ matching accepts Era 7 and Era 12 competitive deed techs
            MethodInfo? parseDeedTechs = typeof(OfficialEnglishLocalization).GetMethod(
                "ParseCompetitiveDeedTechnologies",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert(parseDeedTechs != null, "ParseCompetitiveDeedTechnologies method must exist.");

            using var ms = new MemoryStream();
            WriteLenPrefixedAscii(ms, "Fame_CompetitiveDeed_ResearchTechnology_Quantum");
            WriteLenPrefixedAscii(ms, "Technology_Era7_01");
            WriteLenPrefixedAscii(ms, "Fame_CompetitiveDeed_ResearchTechnology_Singularity");
            WriteLenPrefixedAscii(ms, "Technology_Era12_09");
            WriteLenPrefixedAscii(ms, "Fame_CompetitiveDeed_ResearchTechnology_Printing");
            WriteLenPrefixedAscii(ms, "Technology_Era4_05");
            WriteLenPrefixedAscii(ms, "Fame_CompetitiveDeed_ResearchTechnology_Bogus");
            WriteLenPrefixedAscii(ms, "Technology_EraX_01");
            ms.Write(new byte[64]);

            var deedTechMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            parseDeedTechs!.Invoke(null, new object[] { ms.ToArray(), deedTechMap });
            Assert(deedTechMap.TryGetValue("Fame_CompetitiveDeed_ResearchTechnology_Quantum", out string? t7) && t7 == "Technology_Era7_01" &&
                   deedTechMap.TryGetValue("Fame_CompetitiveDeed_ResearchTechnology_Singularity", out string? t12) && t12 == "Technology_Era12_09" &&
                   deedTechMap.TryGetValue("Fame_CompetitiveDeed_ResearchTechnology_Printing", out string? t4) && t4 == "Technology_Era4_05" &&
                   !deedTechMap.ContainsKey("Fame_CompetitiveDeed_ResearchTechnology_Bogus"),
                $"Era-agnostic ParseCompetitiveDeedTechnologies mismatch: Quantum={deedTechMap.GetValueOrDefault("Fame_CompetitiveDeed_ResearchTechnology_Quantum")}, Singularity={deedTechMap.GetValueOrDefault("Fame_CompetitiveDeed_ResearchTechnology_Singularity")}.");

            // Dynamic enByKey resolution beats hardcoded quarter fallbacks in HumanizeCostTarget and HumanizeCityScopeFilter
            var emptyEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var moddedEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["%ConstructibleExtension_Base_PublicOrderTitle"] = "Civic Forum",
                ["%Extension_Base_MilitaryTitle"] = "Star Bastion",
                ["%Effect_Extension_Base_Food"] = "[FoodColored] Hydro-Dome"
            };

            string modCommons = OfficialEnglishLocalization.HumanizeCostTarget("Effect_Extension_Base_PublicOrder", moddedEn);
            string modMil = OfficialEnglishLocalization.HumanizeCostTarget("Effect_Extension_Base_Military", moddedEn);
            string offCommons = OfficialEnglishLocalization.HumanizeCostTarget("Effect_Extension_Base_PublicOrder", emptyEn);
            string offMil = OfficialEnglishLocalization.HumanizeCostTarget("Effect_Extension_Base_Military", emptyEn);
            Assert(modCommons == "Civic Forum" &&
                   modMil == "Star Bastion" &&
                   offCommons == "Commons Quarter" &&
                   offMil == "Garrison",
                $"HumanizeCostTarget dynamic/offline mismatch: mod=({modCommons}, {modMil}), off=({offCommons}, {offMil}).");

            string? scopeFoodMod = OfficialEnglishLocalization.HumanizeCityScopeFilter("Effect_Extension_Base_Food", moddedEn);
            string? scopePubMod = OfficialEnglishLocalization.HumanizeCityScopeFilter("Effect_Extension_Base_PublicOrder", moddedEn);
            string? scopeMilMod = OfficialEnglishLocalization.HumanizeCityScopeFilter("Effect_Extension_Base_Military", moddedEn);
            string? scopeSciUnmapped = OfficialEnglishLocalization.HumanizeCityScopeFilter("Effect_Extension_Base_Science", moddedEn);
            string? scopeFoodNull = OfficialEnglishLocalization.HumanizeCityScopeFilter("Effect_Extension_Base_Food", null);
            string? scopeFoodEmpty = OfficialEnglishLocalization.HumanizeCityScopeFilter("Effect_Extension_Base_Food", emptyEn);
            Assert(scopeFoodMod == "with Hydro-Dome" &&
                   scopePubMod == "with Civic Forum" &&
                   scopeMilMod == "with Star Bastion" &&
                   scopeSciUnmapped == "requires `Effect_Extension_Base_Science`" &&
                   scopeFoodNull == "with Farmers Quarter" &&
                   scopeFoodEmpty == "with Farmers Quarter",
                $"HumanizeCityScopeFilter dynamic/offline mismatch: foodMod='{scopeFoodMod}', pubMod='{scopePubMod}', milMod='{scopeMilMod}', sciUnmapped='{scopeSciUnmapped}', null='{scopeFoodNull}', empty='{scopeFoodEmpty}'.");

            // LocalizationCore yields generic live/modded description keys before legacy Tier-0 Polytheism/Shamanism aliases
            MethodInfo? enumDescKeys = typeof(OfficialEnglishLocalization).GetMethod(
                "EnumerateDescriptionKeys",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert(enumDescKeys != null, "EnumerateDescriptionKeys method must exist.");

            var t01Keys = ((IEnumerable<string>)enumDescKeys!.Invoke(null, new object[] { "ReligionTenet_Tier0_Tenet01" })!).ToList();
            var t02Keys = ((IEnumerable<string>)enumDescKeys.Invoke(null, new object[] { "ReligionTenet_Tier0_Tenet02" })!).ToList();
            int t01Effect = t01Keys.IndexOf("%Effect_ReligionTenet_Tier0_Tenet01");
            int t01Desc = t01Keys.IndexOf("%ReligionTenet_Tier0_Tenet01Description");
            int t01Legacy = t01Keys.IndexOf("%ReligionTenet_Tier0_PolytheismDescription");
            int t02Effect = t02Keys.IndexOf("%Effect_ReligionTenet_Tier0_Tenet02");
            int t02Desc = t02Keys.IndexOf("%ReligionTenet_Tier0_Tenet02Description");
            int t02Legacy = t02Keys.IndexOf("%ReligionTenet_Tier0_ShamanismDescription");
            Assert(t01Effect >= 0 && t01Desc > t01Effect && t01Legacy > t01Desc &&
                   t02Effect >= 0 && t02Desc > t02Effect && t02Legacy > t02Desc,
                $"Tier-0 legacy aliases must follow generic description keys. T01=({t01Effect},{t01Desc},{t01Legacy}), T02=({t02Effect},{t02Desc},{t02Legacy}).");
        });

        runTest("DeepR18D-2: SocietyAndWondersPromptSection uses live ForbiddenCivic/MutuallyExclusiveCivic on 0.6.17 while keeping legacy pre-0.6.17 State Atheism warning", () =>
        {
            var manuals = new ManualRepository();

            // (a) Live v0.6.17: Civics_Religion06_Choice02 without live ForbiddenCivic must NOT emit hardcoded AUTO-CANCELS;
            //     custom civics with live ForbiddenCivic (+ ForbiddenChoices) and MutuallyExclusiveCivic DO emit dynamic conflict notes.
            var liveView = BuildBaseView(bridgeVersion: "0.6.17");
            liveView.CultureAndCivics.EnactCivicInfluenceCost = 100f;
            liveView.CultureAndCivics.EnactCivicInfluenceCostExact = 100m;
            liveView.CultureAndCivics.CanAffordEnactCivic = true;
            liveView.CultureAndCivics.Civics = new List<CivicStateDto>
            {
                new()
                {
                    DefinitionName = "Civics_Religion01",
                    LocalizedName = "Religious Rites",
                    Status = "Enacted",
                    ActiveChoiceName = "Civics_Religion01_Choice01",
                    LocalizedActiveChoiceName = "Communal Rites"
                },
                new()
                {
                    DefinitionName = "Civics_Religion06",
                    LocalizedName = "Irreligion",
                    Status = "Available",
                    CanEnactNow = true,
                    Choices = new List<CivicChoiceDto>
                    {
                        new() { ChoiceIndex = 0, Name = "Civics_Religion06_Choice01", LocalizedName = "Secularism" },
                        new() { ChoiceIndex = 1, Name = "Civics_Religion06_Choice02", LocalizedName = "State Atheism" }
                    }
                },
                new()
                {
                    DefinitionName = "Civics_Custom_Tradition",
                    LocalizedName = "Guild Tradition",
                    Status = "Enacted",
                    ActiveChoiceName = "Civics_Custom_Tradition_Choice01",
                    LocalizedActiveChoiceName = "Old Charter",
                    ForbiddenCivic = "Civics_Custom_Modern",
                    ForbiddenChoices = new List<string> { "Civics_Custom_Modern_Choice02" }
                },
                new()
                {
                    DefinitionName = "Civics_Custom_Guilds",
                    LocalizedName = "Merchant Leagues",
                    Status = "Enacted",
                    ActiveChoiceName = "Civics_Custom_Guilds_Choice01",
                    LocalizedActiveChoiceName = "Free Ports",
                    MutuallyExclusiveCivic = "Civics_Custom_Modern"
                },
                new()
                {
                    DefinitionName = "Civics_Custom_Modern",
                    LocalizedName = "State Modernization",
                    Status = "Available",
                    CanEnactNow = true,
                    Choices = new List<CivicChoiceDto>
                    {
                        new() { ChoiceIndex = 0, Name = "Civics_Custom_Modern_Choice01", LocalizedName = "Gradual Reform" },
                        new() { ChoiceIndex = 1, Name = "Civics_Custom_Modern_Choice02", LocalizedName = "Total Overhaul" }
                    }
                }
            };
            var (livePrompt, _) = TurnPromptAssembler.Assemble(liveView, manuals);
            Assert(!livePrompt.Contains("AUTO-CANCELS", StringComparison.Ordinal) &&
                   livePrompt.Contains("[Conflicts with enacted civic(s):", StringComparison.Ordinal) &&
                   livePrompt.Contains("Merchant Leagues (`Civics_Custom_Guilds`)", StringComparison.Ordinal) &&
                   livePrompt.Contains("Guild Tradition (`Civics_Custom_Tradition`)", StringComparison.Ordinal),
                $"Live 0.6.17 prompt must use native ForbiddenCivic/MutuallyExclusiveCivic without hardcoded AUTO-CANCELS.\nPrompt:\n{livePrompt}");

            int ch01Idx = livePrompt.IndexOf("Civics_Custom_Modern_Choice01", StringComparison.Ordinal);
            int ch02Idx = livePrompt.IndexOf("Civics_Custom_Modern_Choice02", StringComparison.Ordinal);
            Assert(ch01Idx > 0 && ch02Idx > ch01Idx, "Both custom civic choices must render in [L2.6].");
            string ch01Segment = livePrompt.Substring(ch01Idx, ch02Idx - ch01Idx);
            int ch02LineEnd = livePrompt.IndexOf('\n', ch02Idx);
            string ch02Segment = ch02LineEnd > ch02Idx ? livePrompt.Substring(ch02Idx, ch02LineEnd - ch02Idx) : livePrompt[ch02Idx..];
            Assert(ch01Segment.Contains("Civics_Custom_Guilds", StringComparison.Ordinal) &&
                   !ch01Segment.Contains("Civics_Custom_Tradition", StringComparison.Ordinal) &&
                   ch02Segment.Contains("[Conflicts with enacted civic(s):", StringComparison.Ordinal) &&
                   ch02Segment.Contains("Civics_Custom_Tradition", StringComparison.Ordinal) &&
                   ch02Segment.Contains("Civics_Custom_Guilds", StringComparison.Ordinal),
                $"Choice01 must flag only Guilds and Choice02 must flag both Tradition & Guilds.\nCh01:\n{ch01Segment}\nCh02:\n{ch02Segment}");

            // (b) Legacy pre-0.6.17 archive keeps hardcoded Civics_Religion06_Choice02 AUTO-CANCELS compatibility
            var legacyView = BuildBaseView(bridgeVersion: "0.6.9");
            legacyView.CultureAndCivics.EnactCivicInfluenceCost = 100f;
            legacyView.CultureAndCivics.CanAffordEnactCivic = true;
            legacyView.CultureAndCivics.Civics = new List<CivicStateDto>
            {
                new()
                {
                    DefinitionName = "Civics_Religion01",
                    LocalizedName = "Religious Rites",
                    Status = "Enacted",
                    ActiveChoiceName = "Civics_Religion01_Choice01",
                    LocalizedActiveChoiceName = "Communal Rites",
                    Choices = new List<CivicChoiceDto> { new() { ChoiceIndex = 0, Name = "Civics_Religion01_Choice01", IdeologicalShift = "Economic -3" } }
                },
                new()
                {
                    DefinitionName = "Civics_Religion04",
                    LocalizedName = "Religious Minorities",
                    Status = "Enacted",
                    ActiveChoiceName = "Civics_Religion04_Choice02",
                    LocalizedActiveChoiceName = "Untaxed Minorities",
                    Choices = new List<CivicChoiceDto> { new() { ChoiceIndex = 1, Name = "Civics_Religion04_Choice02", IdeologicalShift = "Order -5" } }
                },
                new()
                {
                    DefinitionName = "Civics_Religion06",
                    LocalizedName = "Irreligion",
                    Status = "Available",
                    CanEnactNow = true,
                    Choices = new List<CivicChoiceDto>
                    {
                        new() { ChoiceIndex = 0, Name = "Civics_Religion06_Choice01", LocalizedName = "Secularism" },
                        new() { ChoiceIndex = 1, Name = "Civics_Religion06_Choice02", LocalizedName = "State Atheism" }
                    }
                }
            };
            var (legacyPrompt, _) = TurnPromptAssembler.Assemble(legacyView, manuals);
            Assert(legacyPrompt.Contains("AUTO-CANCELS 2 ENACTED RELIGIOUS CIVIC(S)", StringComparison.Ordinal),
                $"Legacy pre-0.6.17 prompt must preserve State Atheism AUTO-CANCELS warning.\nPrompt:\n{legacyPrompt}");
        });

        runTest("DeepR18D-3: MapCityLens.CatalogReason requires live evidence on 0.6.17 (no hardcoded 6-quarter unlock list) and V065RenderFacts renders live AffinityTargets at Era 0", () =>
        {
            // (a) Live 0.6.17: Extension_Base_Food with zero live evidence must NOT claim NoValidPlacementHexesInCity
            var liveCityView = BuildBaseView(bridgeVersion: "0.6.17");
            liveCityView.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>
            {
                new() { DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter", Category = "ExtensionDistrict", IsAvailable = true }
            };
            string noEvidence = LiveMapDatabase.ExecuteMapCity(liveCityView, "801", "Extension_Base_Food", compact: true);
            Assert(!noEvidence.Contains("NoValidPlacementHexesInCity", StringComparison.Ordinal) &&
                   noEvidence.Contains("CatalogReason=", StringComparison.Ordinal),
                $"Live 0.6.17 with zero evidence must not hardcode Extension_Base_Food as unlocked. Got:\n{noEvidence}");

            // Built copy in this city provides live evidence -> NoValidPlacementHexesInCity
            liveCityView.Settlements[0].Districts = new List<DistrictCompleteState>
            {
                new() { DefinitionName = "Extension_Base_Food", DistrictType = "Extension", TileIndex = 101 }
            };
            string builtEvidence = LiveMapDatabase.ExecuteMapCity(liveCityView, "801", "Extension_Base_Food", compact: true);
            Assert(builtEvidence.Contains("CatalogReason=NoValidPlacementHexesInCity(", StringComparison.Ordinal) &&
                   builtEvidence.Contains("1 copy(ies) already built here", StringComparison.Ordinal),
                $"Live 0.6.17 with built copy evidence must classify as NoValidPlacementHexesInCity. Got:\n{builtEvidence}");

            // Queued copy also satisfies live evidence inside ResolveMissingCatalogReason directly
            liveCityView.Settlements[0].Districts.Clear();
            liveCityView.Settlements[0].ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Extension_Base_Food" }
            };
            MethodInfo? resolveReason = typeof(LiveMapDatabase).GetMethod(
                "ResolveMissingCatalogReason",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert(resolveReason != null, "ResolveMissingCatalogReason method must exist.");
            string queuedReason = (string)resolveReason!.Invoke(
                null,
                new object?[] { liveCityView, liveCityView.Settlements[0], "Extension_Base_Food", null, "Farmers Quarter", "Food district" })!;
            Assert(queuedReason.StartsWith("NoValidPlacementHexesInCity(", StringComparison.Ordinal),
                $"Live 0.6.17 ResolveMissingCatalogReason with queued copy must classify as NoValidPlacementHexesInCity. Got: '{queuedReason}'");

            // Another own city having it available also provides live evidence
            liveCityView.Settlements[0].ConstructionQueue.Clear();
            liveCityView.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 802UL,
                Name = "Ur",
                Status = "City",
                MainTerritoryIndex = 4,
                AttachedTerritoryIndices = new List<int> { 4 },
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new() { DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", Category = "ExtensionDistrict", IsAvailable = true }
                }
            });
            string otherCityEvidence = LiveMapDatabase.ExecuteMapCity(liveCityView, "801", "Extension_Base_Food", compact: true);
            Assert(otherCityEvidence.Contains("CatalogReason=NoValidPlacementHexesInCity(", StringComparison.Ordinal),
                $"Live 0.6.17 with another city having Extension_Base_Food available must classify as NoValidPlacementHexesInCity. Got:\n{otherCityEvidence}");

            // Legacy pre-0.6.17 archive preserves baseline standard quarter classification with zero live evidence
            var legacyCityView = BuildBaseView(bridgeVersion: "0.6.9");
            legacyCityView.Settlements[0].AvailableConstructions = new List<AvailableConstructionDto>
            {
                new() { DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter", Category = "ExtensionDistrict", IsAvailable = true }
            };
            string legacyBaseline = LiveMapDatabase.ExecuteMapCity(legacyCityView, "801", "Extension_Base_Food", compact: true);
            Assert(legacyBaseline.Contains("CatalogReason=NoValidPlacementHexesInCity(", StringComparison.Ordinal),
                $"Legacy pre-0.6.17 archive must preserve baseline standard quarter fallback. Got:\n{legacyBaseline}");

            // (b) V065RenderFacts.FormatAffinityTargetAvailability renders live AffinityTargets even at CurrentEraIndex == 0
            var era0Aff = BuildBaseView(bridgeVersion: "0.6.17", eraIndex: 0);
            era0Aff.EraAndCulture.AffinityOrientation = "Builder";
            era0Aff.EraAndCulture.AffinityTargets = new AffinityChoiceSet
            {
                ViewerEmpireIndex = era0Aff.Meta.EmpireIndex,
                Turn = era0Aff.Meta.Turn,
                SandboxFrame = era0Aff.Meta.SandboxFrame,
                Ability = AffinityChoices.Builder,
                Targets = new List<AffinityChoice>
                {
                    new()
                    {
                        TargetId = 801UL,
                        FailureFlags = "None",
                        CooldownTurns = 0,
                        ToggledOn = false
                    }
                }
            };
            string era0Rendered = EnginePanelInspector.FormatAffinityTargetAvailability(era0Aff);
            Assert(era0Rendered.Contains(AffinityChoices.Builder, StringComparison.Ordinal) &&
                   era0Rendered.Contains("ready 1/1", StringComparison.Ordinal) &&
                   era0Rendered.Contains("cityId=801", StringComparison.Ordinal),
                $"V065RenderFacts must render live AffinityTargets even at CurrentEraIndex == 0. Got: '{era0Rendered}'");

            // Legacy Era-0 without AffinityTargets stays suppressed (empty string)
            var legacyEra0 = BuildBaseView(bridgeVersion: "0.6.9", eraIndex: 0);
            legacyEra0.EraAndCulture.AffinityOrientation = "Builder";
            legacyEra0.EraAndCulture.AffinityStatus = new Dictionary<string, string> { ["CooldownTurns"] = "2" };
            Assert(EnginePanelInspector.FormatAffinityTargetAvailability(legacyEra0) == string.Empty,
                "Legacy pre-0.6.17 Era-0 view without AffinityTargets must stay suppressed.");
        });

        runTest("DeepR18D-4: DefinitionInspectFormatter no longer claims Luxury-only inspection or hardcodes Strategic01..Strategic08 on live views while preserving FoW", () =>
        {
            var liveView = BuildBaseView(bridgeVersion: "0.6.17");
            liveView.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new() { Name = "Strategic01", LocalizedName = "Horses", IsStrategic = true, HasAppeared = true, IsDiscovered = true },
                new() { Name = "Strategic06", LocalizedName = "Oil", IsStrategic = true, HasAppeared = false },
                new() { Name = "Luxury12", LocalizedName = "Sage", IsStrategic = false, HasAppeared = true, IsDiscovered = true }
            };

            var (_, unsupportedMsg) = DefinitionInspectFormatter.FormatFailure(new DefinitionInspectionDto
            {
                Succeeded = false,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeResource,
                DefinitionName = "Strategic01",
                FailureReason = DefinitionInspectionCodes.FailureReasonUnsupportedDefinitionType
            }, liveView);
            Assert(!unsupportedMsg.Contains("only inspects", StringComparison.OrdinalIgnoreCase) &&
                   !unsupportedMsg.Contains("Strategic01..Strategic08", StringComparison.Ordinal) &&
                   !unsupportedMsg.Contains("`Strategic01`..`Strategic08`", StringComparison.Ordinal) &&
                   unsupportedMsg.Contains("both Luxury and Strategic resources", StringComparison.Ordinal) &&
                   unsupportedMsg.Contains("view_panel(tab=\"economy\")", StringComparison.Ordinal) &&
                   unsupportedMsg.Contains("`Strategic01` (Horses)", StringComparison.Ordinal) &&
                   unsupportedMsg.Contains("`Luxury12` (Sage)", StringComparison.Ordinal) &&
                   !unsupportedMsg.Contains("Oil", StringComparison.Ordinal),
                $"Live 0.6.17 resource failure hint must drop stale Luxury-only/Strategic01..08 claim and keep FoW. Got:\n{unsupportedMsg}");

            var (_, notFoundNullMsg) = DefinitionInspectFormatter.FormatFailure(new DefinitionInspectionDto
            {
                Succeeded = false,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeResource,
                DefinitionName = "Strategic99",
                FailureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound
            }, null);
            Assert(!notFoundNullMsg.Contains("only inspects", StringComparison.OrdinalIgnoreCase) &&
                   !notFoundNullMsg.Contains("Strategic08", StringComparison.Ordinal) &&
                   notFoundNullMsg.Contains("view_panel(tab=\"economy\")", StringComparison.Ordinal),
                $"Null-view resource failure hint must stay range-free and accurate. Got:\n{notFoundNullMsg}");
        });

        runTest("DeepR18D-5: Strict line caps (<= 980 on all 7 owned files, <= 975 on DefinitionInspectFormatter) and zero LocalEmpire/EffectMapper", () =>
        {
            string root = FindRepoRoot();
            (string RelPath, int MaxLines, bool StrictEffectMapper, bool CheckForbidden)[] owned =
            {
                ("src/HumankindArena.CliHost/Localization/AssetBundleParser.cs", 980, true, true),
                ("src/HumankindArena.CliHost/Localization/LocalizationCore.cs", 980, true, true),
                ("src/HumankindArena.CliHost/Prompts/Sections/SocietyAndWondersPromptSection.cs", 980, true, true),
                ("src/HumankindArena.CliHost/Map/MapCityLens.CatalogReason.cs", 980, true, true),
                ("src/HumankindArena.CliHost/Panels/V065RenderFacts.cs", 980, true, true),
                ("src/HumankindArena.Orchestrator/Tools/DefinitionInspectFormatter.cs", 975, false, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound18DZeroHardcodingPurge3Tests.cs", 980, false, false)
            };

            foreach (var (relPath, maxLines, strictEffectMapper, checkForbidden) in owned)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Owned file missing: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Owned file {relPath} has {lines.Length} lines (strict cap <= {maxLines}).");
                if (checkForbidden)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.Ordinal),
                        $"Owned file {relPath} must contain zero LocalEmpire references.");
                    if (strictEffectMapper)
                    {
                        Assert(!raw.Contains("EffectMapper", StringComparison.Ordinal),
                            $"Owned file {relPath} must contain zero EffectMapper references.");
                    }
                    else
                    {
                        Assert(!Regex.IsMatch(raw, @"\bEffectMapper\b"),
                            $"Owned file {relPath} must contain zero standalone EffectMapper references.");
                    }
                }
            }
        });
    }
}
