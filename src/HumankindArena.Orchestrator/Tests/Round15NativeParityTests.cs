using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 15 Track A behavioral, contract, hygiene, and PE-metadata parity tests:
///  - R15A-1: Unhandled vanilla SimulationEventEffect subtypes in CivicChoiceNativeEffects.Extra (no silent drop on ForceImperialism / RaiseOveruseFlag / etc.).
///  - R15A-2: Native Bridge EffectLines for Tenets, Ideology Sections, visible Wonders (with HiddenWonderCard FoW guard), revealed Resources (with HasAppeared+IsDiscovered+HaveGodAccess FoW guard), and Narrative TargetScope.
///  - R15A-3: Technology L1 DepartmentOfScience.Technologies + TechnologicalEras (EraUnlockStates) primary wiring (preserving exposure_limits retired nulls) + L1 Global Pollution + EndGameCondition_EndGameResearchesDone.RequiredTechnologies + MetaEraL1 dedup.
///  - R15A-4: EraStarProgress native ILocalizationService parameterized formatting (threshold, score) and {2} / icon-token cleanup.
///  - R15A-5: PE metadata parity against Managed DLLs for every newly referenced native symbol + strict <= 970 line caps + zero LocalEmpire / forbidden Extractor symbols.
/// </summary>
internal static class Round15NativeParityTests
{
    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }
        throw new InvalidOperationException("Unable to locate HumankindLLMArena.sln.");
    }

    private static string StripCSharpComments(string src)
    {
        string noBlock = Regex.Replace(src, @"/\*[\s\S]*?\*/", string.Empty);
        return Regex.Replace(noBlock, @"//[^\r\n]*", string.Empty);
    }

    private static Dictionary<string, (HashSet<string> Fields, HashSet<string> Methods)> ReadPeTypeMembers(
        string dllPath, params string[] fullTypeNames)
    {
        var wanted = new HashSet<string>(fullTypeNames, StringComparer.Ordinal);
        var result = new Dictionary<string, (HashSet<string> Fields, HashSet<string> Methods)>(StringComparer.Ordinal);
        using var fs = File.OpenRead(dllPath);
        using var pe = new PEReader(fs);
        MetadataReader mr = pe.GetMetadataReader();
        foreach (TypeDefinitionHandle tdh in mr.TypeDefinitions)
        {
            TypeDefinition td = mr.GetTypeDefinition(tdh);
            string ns = mr.GetString(td.Namespace);
            string name = mr.GetString(td.Name);
            string full = string.IsNullOrEmpty(ns) ? name : ns + "." + name;
            if (!wanted.Contains(full)) continue;
            var fields = new HashSet<string>(StringComparer.Ordinal);
            foreach (FieldDefinitionHandle fdh in td.GetFields())
                fields.Add(mr.GetString(mr.GetFieldDefinition(fdh).Name));
            var methods = new HashSet<string>(StringComparer.Ordinal);
            foreach (MethodDefinitionHandle mdh in td.GetMethods())
                methods.Add(mr.GetString(mr.GetMethodDefinition(mdh).Name));
            result[full] = (fields, methods);
        }
        return result;
    }

    public static void Register(Action<string, Action> Run, Action<bool, string> Assert)
    {
        Run("R15A-1: CivicChoiceNativeEffects.Extra handles all 14 previously unhandled SimulationEventEffect subtypes without silent drops", () =>
        {
            string root = FindRepoRoot();
            string mainCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "CivicChoiceNativeEffects.cs")));
            string extraCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "CivicChoiceNativeEffects.Extra.cs")));

            Assert(mainCode.Contains("TryCollectExtraEffect(", StringComparison.Ordinal),
                "CivicChoiceNativeEffects.cs must delegate unhandled subtypes to TryCollectExtraEffect.");

            string[] requiredSubtypes =
            {
                "SimulationEventEffect_ForceAntiImperialism",
                "SimulationEventEffect_ForceImperialism",
                "SimulationEventEffect_RaiseOveruseFlag",
                "SimulationEventEffect_ForceAtheism",
                "SimulationEventEffect_ForceSecular",
                "SimulationEventEffect_ForceBuyOutpostWithMoney",
                "SimulationEventEffect_AddBuyoutWithInfluence",
                "SimulationEventEffect_ApplyExperienceModifier",
                "SimulationEventEffect_AddEmpireWidePathfindingFlags",
                "SimulationEventEffect_UnlockSettlementStartingPackage",
                "SimulationEventEffect_AddEmpireBattleAbility",
                "SimulationEventEffect_UnlockResource",
                "SimulationEventEffect_ProhibitResource",
                "SimulationEventEffect_UpgradeAllRoads"
            };
            foreach (string subtype in requiredSubtypes)
            {
                Assert(extraCode.Contains(subtype, StringComparison.Ordinal),
                    $"CivicChoiceNativeEffects.Extra.cs missing explicit handler for {subtype}.");
            }
        });

        Run("R15A-2: NativeDescriptorEffectFormatter populates Tenets, Ideology, visible Wonders, revealed Resources & Narrative TargetScope with FoW guards", () =>
        {
            string root = FindRepoRoot();
            string fmtCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "NativeDescriptorEffectFormatter.cs")));
            string tenetCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "ReligionTenetFacts.cs")));
            string ideoCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "IdeologySections.cs")));
            string wonderCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SocietyWondersEventsExtractor.WondersProjects.cs")));
            string metaEconCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraEconomyExtractor.cs")));
            string socCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SocietyWondersEventsExtractor.cs")));

            Assert(fmtCode.Contains("IsVisibleWonderCard(", StringComparison.Ordinal) &&
                   fmtCode.Contains("ArtificialWonderLockedByEra", StringComparison.Ordinal) &&
                   fmtCode.Contains("wonderDto.EffectLines.Clear()", StringComparison.Ordinal),
                "PopulateWonderEffects must mirror PlayerViewBoundary.HiddenWonderCard and clear hidden cards.");

            Assert(fmtCode.Contains("!resDto.HasAppeared || !resDto.IsDiscovered", StringComparison.Ordinal) &&
                   fmtCode.Contains("resDto.HaveGodAccess == true", StringComparison.Ordinal),
                "PopulateResourceEffects must strictly gate on HasAppeared && IsDiscovered && !HaveGodAccess.");

            Assert(tenetCode.Contains("NativeDescriptorEffectFormatter.PopulateTenetEffects(", StringComparison.Ordinal),
                "ReligionTenetFacts must call NativeDescriptorEffectFormatter.PopulateTenetEffects.");
            Assert(socCode.Contains("TenetsEffectsPopulatedByBridge = true", StringComparison.Ordinal) &&
                   socCode.Contains("NativeDescriptorEffectFormatter.IsTenetDatabaseReady()", StringComparison.Ordinal),
                "ExtractDomain7Religion must set TenetsEffectsPopulatedByBridge when tenet database is ready.");
            Assert(ideoCode.Contains("NativeDescriptorEffectFormatter.PopulateIdeologySectionEffects(", StringComparison.Ordinal),
                "IdeologySections must populate EffectLines natively via NativeDescriptorEffectFormatter.");
            Assert(wonderCode.Contains("NativeDescriptorEffectFormatter.PopulateWonderEffects(", StringComparison.Ordinal),
                "WondersProjects must populate visible wonder EffectLines natively via NativeDescriptorEffectFormatter.");

            int godGuardIdx = metaEconCode.IndexOf("if (resDto.HaveGodAccess==true)", StringComparison.Ordinal);
            int resPopIdx = metaEconCode.IndexOf("NativeDescriptorEffectFormatter.PopulateResourceEffects(resDto)", StringComparison.Ordinal);
            Assert(godGuardIdx > 0 && resPopIdx > godGuardIdx,
                "MetaEraEconomyExtractor must call PopulateResourceEffects strictly AFTER the HaveGodAccess guard.");

            Assert(socCode.Contains("row.TargetScope = st.TargetID.Trim()", StringComparison.Ordinal) &&
                   socCode.Contains("row.TargetScope = city.TargetID.Trim()", StringComparison.Ordinal),
                "PublicEffect must forward native TargetID into NarrativeEffectDto.TargetScope.");
        });

        Run("R15A-3: Synchronous L1 Technology/TechnologicalEras, L1 Global Pollution, ResearchesDone & MetaEraL1 dedup preserve exposure_limits", () =>
        {
            string root = FindRepoRoot();
            string sciCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SciencePrerequisites.cs")));
            string socCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SocietyWondersEventsExtractor.cs")));
            string pollCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "LateWarL1Pools.cs")));
            string metaEconCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraEconomyExtractor.cs")));
            string coreCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "StateExtractorCore.cs")));
            string endGameCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "EndGameFacts.cs")));

            Assert(sciCode.Contains("TechnologicalEras", StringComparison.Ordinal) &&
                   sciCode.Contains("TryReadL1TechnologiesAndEras", StringComparison.Ordinal),
                "SciencePrerequisites must read L1 DepartmentOfScience.Technologies and TechnologicalEras.");
            Assert(socCode.Contains("TryReadL1TechnologiesAndEras(", StringComparison.Ordinal) &&
                   socCode.Contains("t.EraUnlockStates.AddRange(l1Eras)", StringComparison.Ordinal),
                "ExtractDomain5Technology must use L1 Technologies primary and populate EraUnlockStates.");
            // Retired exposure_limits fields MUST never be written in ExtractDomain5Technology.
            int techStart = socCode.IndexOf("ExtractDomain5Technology(", StringComparison.Ordinal);
            int techEnd = socCode.IndexOf("ExtractDomain6CultureAndCivics(", StringComparison.Ordinal);
            string techMethod = socCode.Substring(techStart, techEnd - techStart);
            Assert(!techMethod.Contains("DefinitionEffects", StringComparison.Ordinal) &&
                   !techMethod.Contains(".UnlockInfo", StringComparison.Ordinal),
                "ExtractDomain5Technology must NEVER write retired exposure_limits fields DefinitionEffects / UnlockInfo.");

            Assert(pollCode.Contains("TryReadGlobalPollutionSummary(", StringComparison.Ordinal) &&
                   pollCode.Contains("TryReadEndGamePollutionThreshold(", StringComparison.Ordinal) &&
                   pollCode.Contains("GetEndGamePollutionThreshold", StringComparison.Ordinal),
                "LateWarL1Pools must expose synchronous L1 PollutionManager/WorldAtmosphere summary & threshold.");
            Assert(metaEconCode.Contains("LateWarL1Pools.TryReadGlobalPollutionSummary(", StringComparison.Ordinal),
                "MetaEraEconomyExtractor must prefer L1 global pollution summary ahead of AISnapshots.Pollution.");
            Assert(endGameCode.Contains("LateWarL1Pools.TryReadEndGamePollutionThreshold(", StringComparison.Ordinal) &&
                   endGameCode.Contains("dto.RequiredTechnologies.Add(", StringComparison.Ordinal),
                "EndGameFacts must prefer L1 pollution threshold and populate RequiredTechnologies on ResearchesDone.");

            // Verify MetaEraL1Facts.TryReadMetaAndEconomy is called once in StateExtractorCore, zero times in MetaEraEconomyExtractor.
            Assert(coreCode.Contains("MetaEraL1Facts.TryReadMetaAndEconomy(", StringComparison.Ordinal) &&
                   !metaEconCode.Contains("MetaEraL1Facts.TryReadMetaAndEconomy(", StringComparison.Ordinal),
                "MetaEraL1Facts.TryReadMetaAndEconomy must be deduplicated into a single read per viewer frame in StateExtractorCore.");
        });

        Run("R15A-4: EraStarProgress uses native ILocalizationService parameterized formatting and cleans {2} / icon tokens", () =>
        {
            string root = FindRepoRoot();
            string locCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "LocalizationResolver.cs")));
            string starCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "EraStarProgress.cs")));

            Assert(locCode.Contains("LocalizeKeyWithParams(", StringComparison.Ordinal) &&
                   locCode.Contains("LocalizedStringParameter", StringComparison.Ordinal),
                "LocalizationResolver must expose native ILocalizationService parameterized lookup.");
            Assert(starCode.Contains("LocalizationResolver.LocalizeKeyWithParams(", StringComparison.Ordinal) &&
                   starCode.Contains("FormatEraStarDescriptionText(", StringComparison.Ordinal) &&
                   starCode.Contains("\"{2}\"", StringComparison.Ordinal),
                "EraStarProgress must pass (threshold, score) via native LocalizeKeyWithParams and clean {2} / rich-text icon tokens.");
        });

        Run("R15A-5: PE metadata parity against Managed DLLs + strict <=970 line caps & zero forbidden Bridge symbols", () =>
        {
            string root = FindRepoRoot();
            string? gameDir = Environment.GetEnvironmentVariable("HUMANKIND_INSTALL_DIR");
            if (string.IsNullOrWhiteSpace(gameDir))
                gameDir = Environment.GetEnvironmentVariable("HUMANKIND_GAME_DIR");
            if (string.IsNullOrWhiteSpace(gameDir))
                gameDir = @".local\HUMANKIND";
            string managed = Path.Combine(gameDir, "Humankind_Data", "Managed");
            string fpDll = Path.Combine(managed, "Amplitude.Mercury.Firstpass.dll");
            string dataDll = Path.Combine(managed, "Amplitude.Mercury.Data.dll");
            string fwDll = Path.Combine(managed, "Amplitude.Framework.dll");

            if (File.Exists(fpDll))
            {
                var fp = ReadPeTypeMembers(fpDll,
                    "Amplitude.Mercury.Simulation.DepartmentOfScience",
                    "Amplitude.Mercury.Simulation.Technology",
                    "Amplitude.Mercury.Simulation.TechnologicalEra",
                    "Amplitude.Mercury.Simulation.PollutionManager",
                    "Amplitude.Mercury.Simulation.WorldAtmosphere");

                Assert(fp.TryGetValue("Amplitude.Mercury.Simulation.DepartmentOfScience", out var ds) &&
                       ds.Fields.Contains("Technologies") && ds.Fields.Contains("TechnologicalEras"),
                    "DepartmentOfScience.Technologies / TechnologicalEras missing in Firstpass DLL.");
                Assert(fp.TryGetValue("Amplitude.Mercury.Simulation.Technology", out var tech) &&
                       tech.Fields.Contains("TechnologyDefinition") && tech.Fields.Contains("EraIndex") &&
                       tech.Fields.Contains("TechnologyState") && tech.Fields.Contains("Cost") &&
                       tech.Fields.Contains("InvestedResource"),
                    "Simulation.Technology fields missing in Firstpass DLL.");
                Assert(fp.TryGetValue("Amplitude.Mercury.Simulation.TechnologicalEra", out var era) &&
                       era.Fields.Contains("TechnologicalEraState") && era.Fields.Contains("EraDefinition"),
                    "Simulation.TechnologicalEra fields missing in Firstpass DLL.");
                Assert(fp.TryGetValue("Amplitude.Mercury.Simulation.PollutionManager", out var pm) &&
                       pm.Fields.Contains("WorldAtmosphere") && pm.Fields.Contains("PollutionDefinition") &&
                       pm.Methods.Contains("GetEndGamePollutionThreshold"),
                    "PollutionManager members missing in Firstpass DLL.");
                Assert(fp.TryGetValue("Amplitude.Mercury.Simulation.WorldAtmosphere", out var wa) &&
                       wa.Fields.Contains("PollutionStock") && wa.Fields.Contains("PollutionNet") &&
                       wa.Fields.Contains("WorldSizeFactor") && wa.Fields.Contains("TopPolluter"),
                    "WorldAtmosphere fields missing in Firstpass DLL.");
            }

            if (File.Exists(dataDll))
            {
                var data = ReadPeTypeMembers(dataDll,
                    "Amplitude.Mercury.Data.Simulation.EndGameCondition_EndGameResearchesDone",
                    "Amplitude.Mercury.Data.Simulation.SimulationEventEffect_ApplyStatus",
                    "Amplitude.Mercury.Data.Simulation.SimulationEventEffect_AddSettlementEventStatus",
                    "Amplitude.Mercury.Data.Simulation.PollutionDefinition",
                    "Amplitude.Mercury.Data.Simulation.SimulationEventEffect_ForceImperialism",
                    "Amplitude.Mercury.Data.Simulation.SimulationEventEffect_RaiseOveruseFlag",
                    "Amplitude.Mercury.Data.Simulation.SimulationEventEffect_ForceAtheism",
                    "Amplitude.Mercury.Data.Simulation.SimulationEventEffect_ForceSecular",
                    "Amplitude.Mercury.Data.Simulation.SimulationEventEffect_ForceBuyOutpostWithMoney",
                    "Amplitude.Mercury.Data.Simulation.SimulationEventEffect_AddBuyoutWithInfluence");

                Assert(data.TryGetValue("Amplitude.Mercury.Data.Simulation.EndGameCondition_EndGameResearchesDone", out var rd) &&
                       rd.Fields.Contains("Technologies"),
                    "EndGameCondition_EndGameResearchesDone.Technologies missing in Data DLL.");
                Assert(data.TryGetValue("Amplitude.Mercury.Data.Simulation.SimulationEventEffect_ApplyStatus", out var ast) &&
                       ast.Fields.Contains("TargetID"),
                    "SimulationEventEffect_ApplyStatus.TargetID missing in Data DLL.");
                Assert(data.TryGetValue("Amplitude.Mercury.Data.Simulation.SimulationEventEffect_AddSettlementEventStatus", out var sst) &&
                       sst.Fields.Contains("TargetID"),
                    "SimulationEventEffect_AddSettlementEventStatus.TargetID missing in Data DLL.");
                Assert(data.TryGetValue("Amplitude.Mercury.Data.Simulation.PollutionDefinition", out var pdef) &&
                       pdef.Fields.Contains("AtmospherePollution"),
                    "PollutionDefinition.AtmospherePollution missing in Data DLL.");
                Assert(data.ContainsKey("Amplitude.Mercury.Data.Simulation.SimulationEventEffect_ForceImperialism") &&
                       data.ContainsKey("Amplitude.Mercury.Data.Simulation.SimulationEventEffect_RaiseOveruseFlag") &&
                       data.ContainsKey("Amplitude.Mercury.Data.Simulation.SimulationEventEffect_ForceAtheism") &&
                       data.ContainsKey("Amplitude.Mercury.Data.Simulation.SimulationEventEffect_ForceSecular") &&
                       data.ContainsKey("Amplitude.Mercury.Data.Simulation.SimulationEventEffect_ForceBuyOutpostWithMoney") &&
                       data.ContainsKey("Amplitude.Mercury.Data.Simulation.SimulationEventEffect_AddBuyoutWithInfluence"),
                    "Expected SimulationEventEffect_* subtypes missing in Data DLL.");
            }

            if (File.Exists(fwDll))
            {
                var fw = ReadPeTypeMembers(fwDll,
                    "Amplitude.Framework.Localization.LocalizedStringParameter",
                    "Amplitude.Framework.Localization.ILocalizationService");
                Assert(fw.TryGetValue("Amplitude.Framework.Localization.LocalizedStringParameter", out var lsp) &&
                       lsp.Fields.Contains("StringValue") && lsp.Fields.Contains("FloatValue"),
                    "LocalizedStringParameter fields missing in Framework DLL.");
                Assert(fw.TryGetValue("Amplitude.Framework.Localization.ILocalizationService", out var ils) &&
                       ils.Methods.Contains("Localize"),
                    "ILocalizationService.Localize missing in Framework DLL.");
            }

            string forbiddenLocal = "Local" + "Empire";
            string[] forbiddenExtractorTokens =
            {
                forbiddenLocal,
                "Effect" + "Mapper",
                "Definition" + "Inspector",
                "DefinitionEffect" + "Cache"
            };
            string[] ownedBridgeFiles =
            {
                @"src\HumankindLLMBridge\CivicChoiceNativeEffects.cs",
                @"src\HumankindLLMBridge\CivicChoiceNativeEffects.Extra.cs",
                @"src\HumankindLLMBridge\NativeDescriptorEffectFormatter.cs",
                @"src\HumankindLLMBridge\LocalizationResolver.cs",
                @"src\HumankindLLMBridge\Extractors\IdeologySections.cs",
                @"src\HumankindLLMBridge\Extractors\ReligionTenetFacts.cs",
                @"src\HumankindLLMBridge\Extractors\SocietyWondersEventsExtractor.cs",
                @"src\HumankindLLMBridge\Extractors\SocietyWondersEventsExtractor.WondersProjects.cs",
                @"src\HumankindLLMBridge\Extractors\SciencePrerequisites.cs",
                @"src\HumankindLLMBridge\Extractors\MetaEraEconomyExtractor.cs",
                @"src\HumankindLLMBridge\Extractors\StateExtractorCore.cs",
                @"src\HumankindLLMBridge\Extractors\LateWarL1Pools.cs",
                @"src\HumankindLLMBridge\Extractors\EndGameFacts.cs",
                @"src\HumankindLLMBridge\Extractors\EraStarProgress.cs",
                @"src\HumankindArena.Contracts\ProgressionAndSocietyModels.cs",
                @"src\HumankindArena.Contracts\ResearchModels.cs",
                @"src\HumankindArena.Contracts\EndGameModels.cs"
            };

            foreach (string rel in ownedBridgeFiles)
            {
                string full = Path.Combine(root, rel);
                string[] lines = File.ReadAllLines(full);
                Assert(lines.Length <= 970, $"Round 15 Track A file {rel} has {lines.Length} lines (must be <= 970).");
                string clean = StripCSharpComments(string.Join("\n", lines));
                // Allow host-overview DTO field `LocalEmpireIndex = SpectatorController.LocalSeat()` in StateExtractorCore only.
                string cleanCheck = rel.EndsWith("StateExtractorCore.cs", StringComparison.Ordinal)
                    ? clean.Replace("LocalEmpireIndex", string.Empty, StringComparison.Ordinal)
                    : clean;
                Assert(!cleanCheck.Contains(forbiddenLocal, StringComparison.Ordinal),
                    $"Round 15 Track A file {rel} must never reference {forbiddenLocal}.");
                if (rel.Contains(@"\Extractors\", StringComparison.Ordinal))
                {
                    foreach (string tok in forbiddenExtractorTokens)
                    {
                        Assert(!cleanCheck.Contains(tok, StringComparison.Ordinal),
                            $"Extractor file {rel} must not reference forbidden symbol {tok}.");
                    }
                }
            }
        });
    }
}
