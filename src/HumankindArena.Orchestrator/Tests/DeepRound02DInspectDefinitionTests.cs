using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunDeepRound02DInspectDefinitionTests(Action<string, Action> Run)
    {
        Run("DeepR2D-1: All 10 unblocked/new definitionTypes + district/infrastructure/ideology aliases accepted across Contracts, Catalog & Formatter", () =>
        {
            string[] addedTypes =
            {
                "ideology", "ideologySection", "diplomacy", "diplomaticAbility", "agreement",
                "unitAbility", "terrain", "grievance", "era", "pollution"
            };

            Assert(DefinitionInspectionCodes.SupportedDefinitionTypes.Count == 20,
                $"Expected 20 canonical supported definition types (got {DefinitionInspectionCodes.SupportedDefinitionTypes.Count}).");
            Assert(DefinitionInspectionCodes.SupportedDefinitionTypes[9] == "faction",
                "Original 10-element v0.6.5 prefix must stay byte-stable with `faction` at index 9.");

            var spec = TurnToolCatalog.AllSpecs["inspect_definition"];
            var schemaEnum = JsonSerializer.SerializeToElement(spec.OpenAiDefinition)
                .GetProperty("function").GetProperty("parameters").GetProperty("properties")
                .GetProperty("definitionType").GetProperty("enum")
                .EnumerateArray().Select(e => e.GetString()).ToList();
            Assert(schemaEnum.SequenceEqual(DefinitionInspectionCodes.SupportedDefinitionTypes),
                "inspect_definition schema enum must match DefinitionInspectionCodes.SupportedDefinitionTypes in exact order.");

            var liveView = Batch2BaseView(0);
            liveView.Meta.BridgeVersion = "0.6.17";
            foreach (string t in addedTypes)
            {
                Assert(DefinitionInspectionCodes.NormalizeDefinitionType(t) == t &&
                       DefinitionInspectionCodes.NormalizeDefinitionType(t.ToUpperInvariant()) == t &&
                       DefinitionInspectionCodes.IsSupportedDefinitionType(t),
                    $"Definition type `{t}` must normalize canonically.");
                Assert(schemaEnum.Contains(t), $"Tool schema enum must expose `{t}`.");
                var (req, err, code) = DefinitionInspectFormatter.BuildInspectionRequest(
                    new Dictionary<string, string> { ["definitionType"] = t, ["definitionName"] = "SampleDef" }, liveView);
                Assert(req != null && err == null && code.Length == 0 && req.DefinitionType == t,
                    $"Formatter must build request for `{t}` (err={err}).");
            }

            // Live R1 bug repro: LLMs naturally pass definitionType="district" or "infrastructure" for Extension_Base_MissileSilo.
            foreach (string alias in new[] { "district", "DISTRICT", "infrastructure", "Infrastructure" })
            {
                Assert(DefinitionInspectionCodes.NormalizeDefinitionType(alias) == DefinitionInspectionCodes.DefinitionTypeConstructible,
                    $"Alias `{alias}` must normalize to `constructible`.");
                var (req, err, _) = DefinitionInspectFormatter.BuildInspectionRequest(
                    new Dictionary<string, string> { ["definitionType"] = alias, ["definitionName"] = "Extension_Base_MissileSilo" }, liveView);
                Assert(req != null && err == null &&
                       req.DefinitionType == DefinitionInspectionCodes.DefinitionTypeConstructible &&
                       req.DefinitionName == "Extension_Base_MissileSilo",
                    $"Alias `{alias}` must build a constructible request for Extension_Base_MissileSilo (err={err}).");
            }

            Assert(DefinitionInspectionCodes.NormalizeDefinitionType("ideologyAxis") == DefinitionInspectionCodes.DefinitionTypeIdeology &&
                   DefinitionInspectionCodes.NormalizeDefinitionType("ideologyCombination") == DefinitionInspectionCodes.DefinitionTypeIdeology,
                "ideologyAxis / ideologyCombination aliases must normalize to `ideology`.");
            Assert(DefinitionInspectionCodes.NormalizeDefinitionType("narrativeChoice").Length == 0,
                "Unsupported instance-only types must still fail closed.");
        });

        Run("DeepR2D-2: choiceName accepted for civic, ideology, ideologySection, diplomaticAbility, agreement and validated by DefinitionInspectionSession", () =>
        {
            var view = Batch2BaseView(1);
            view.Meta.BridgeVersion = "0.6.17";
            view.Meta.Turn = 356;
            view.Meta.SandboxFrame = 900;
            view.Meta.GameId = "t356-match";
            view.Meta.LoadId = "definition-test";

            foreach (string t in new[] { "civic", "ideology", "ideologySection", "diplomaticAbility", "agreement" })
            {
                Assert(DefinitionInspectionCodes.SupportsChoiceName(t), $"SupportsChoiceName must allow `{t}`.");
                var (req, err, code) = DefinitionInspectFormatter.BuildInspectionRequest(
                    new Dictionary<string, string>
                    {
                        ["definitionType"] = t,
                        ["definitionName"] = "TestDef",
                        ["choiceName"] = "TestChoice"
                    }, view);
                Assert(req != null && err == null && code.Length == 0 && req.ChoiceName == "TestChoice",
                    $"choiceName must be accepted on live view for `{t}` (err={err}, code={code}).");

                var dto = new DefinitionInspectionDto
                {
                    Succeeded = true,
                    ViewerEmpireIndex = view.Meta.EmpireIndex,
                    Turn = view.Meta.Turn,
                    SandboxFrame = view.Meta.SandboxFrame,
                    GameId = view.Meta.GameId, LoadId = view.Meta.LoadId,
                    Source = DefinitionInspectionCodes.SourceEngine,
                    DefinitionType = t,
                    DefinitionName = "TestDef",
                    ChoiceName = "TestChoice"
                };
                Assert(DefinitionInspectionSession.MatchesRequest(req!, dto, view),
                    $"MatchesRequest must accept matching ChoiceName for `{t}`.");
                dto.ChoiceName = "WrongChoice";
                Assert(!DefinitionInspectionSession.MatchesRequest(req!, dto, view),
                    $"MatchesRequest must reject mismatched ChoiceName for `{t}`.");
            }

            foreach (string disallowed in new[] { "unit", "constructible", "terrain", "grievance", "era", "pollution", "unitAbility" })
            {
                Assert(!DefinitionInspectionCodes.SupportsChoiceName(disallowed), $"SupportsChoiceName must reject `{disallowed}`.");
                var (req, _, code) = DefinitionInspectFormatter.BuildInspectionRequest(
                    new Dictionary<string, string>
                    {
                        ["definitionType"] = disallowed,
                        ["definitionName"] = "TestDef",
                        ["choiceName"] = "Bogus"
                    }, view);
                Assert(req == null && code == "ChoiceContext",
                    $"choiceName must still fail closed with ChoiceContext for `{disallowed}` (got code={code}).");
            }

            // Canonical alias matching in MatchesRequest for Bridge-normalized status/terrain/unitAbility/resource.
            var statusReq = new DefinitionInspectionRequestDto { DefinitionType = "status", DefinitionName = "Status_City_SomeCustom" };
            var statusDto = new DefinitionInspectionDto
            {
                Succeeded = true, ViewerEmpireIndex = 1, Turn = 356, SandboxFrame = 900, GameId = "t356-match", LoadId = view.Meta.LoadId,
                Source = DefinitionInspectionCodes.SourceEngine, DefinitionType = "status", DefinitionName = "Status_Settlement_SomeCustom"
            };
            Assert(DefinitionInspectionSession.MatchesRequest(statusReq, statusDto, view),
                "MatchesRequest must accept dynamic Bridge Status_City_* <-> Status_Settlement_* normalization.");
            statusDto.DefinitionName = "Status_Settlement_Unrelated";
            Assert(!DefinitionInspectionSession.MatchesRequest(statusReq, statusDto, view),
                "MatchesRequest must reject unrelated status definitions.");
        });

        Run("DeepR2D-3: unit formatting deduplicates identical UnitStats lines cleanly and labels Base UnitStats vs Additional Descriptor Modifiers", () =>
        {
            var view = Batch2BaseView(0);
            var dto = new DefinitionInspectionDto
            {
                Succeeded = true,
                Source = DefinitionInspectionCodes.SourceEngine,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeUnit,
                DefinitionName = "AirUnit_Era6_Turkey_StealthyOperativeMissiles",
                LocalizedName = "Stealthy Operative Missiles",
                ViewerEmpireIndex = 0,
                Turn = 356,
                Groups =
                {
                    new DefinitionEffectGroupDto
                    {
                        Context = "UnitStats",
                        Label = "Base UnitStats",
                        EngineSource = "GetUnitProperties(def, Zero)",
                        BooleanValues = { ["IsAir"] = true, ["IsNaval"] = false },
                        NumericValues = { ["HitPoints"] = 100m, ["CombatStrength"] = 54m, ["StealthValue"] = 0m, ["StealthMax"] = 20m },
                        // Simulate legacy Bridge echoing UnitStats verbatim into EffectLines plus one distinct effect line:
                        EffectLines = { "IsAir: true", "IsNaval: false", "HitPoints: 100", "CombatStrength: 54", "StealthValue: 0", "StealthMax: 20", "+10% Combat Strength when undetected" },
                        Notes = { "UnitAbilities (inspectable via definitionType=unitAbility): UnitAbility_Stealth, UnitAbility_MissileStrike" }
                    },
                    new DefinitionEffectGroupDto
                    {
                        Context = "Descriptors",
                        Label = "Additional Descriptor Modifiers",
                        EngineSource = "GetUnlockEmpireBonusEffects(unit.AllDescriptors)",
                        EffectLines = { "+20 StealthValue", "Ignores Zone of Control" }
                    }
                }
            };

            string rendered = DefinitionInspectFormatter.FormatResult(dto, view, includeDiagnostics: false);
            Assert(rendered.Contains("Base UnitStats:", StringComparison.Ordinal) &&
                   rendered.Contains("Additional Descriptor Modifiers:", StringComparison.Ordinal),
                "Unit card must label Base UnitStats vs Additional Descriptor Modifiers clearly.\n" + rendered);
            Assert(!rendered.Contains("Effects (conditional/structured):", StringComparison.Ordinal),
                "Unit card must not emit duplicate Effects (conditional/structured) for UnitStats.");
            Assert(rendered.Split("IsAir: true").Length == 2 &&
                   rendered.Split("HitPoints: 100").Length == 2 &&
                   rendered.Split("StealthValue: 0").Length == 2 &&
                   rendered.Split("StealthMax: 20").Length == 2,
                "UnitStats lines must appear exactly ONCE (no 2x duplicated 22-line block).\n" + rendered);
            Assert(rendered.Contains("+20 StealthValue", StringComparison.Ordinal) &&
                   rendered.Contains("+10% Combat Strength when undetected", StringComparison.Ordinal) &&
                   rendered.Contains("Ignores Zone of Control", StringComparison.Ordinal),
                "Distinct descriptor modifiers must never be stripped during deduplication.\n" + rendered);
        });

        Run("DeepR2D-4: Bridge source contracts (dynamic agreement reflection, Extended DB resolvers, zero LocalEmpire/EffectMapper leaks, strict line caps)", () =>
        {
            string societyPath = Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "DefinitionInspector.Society.cs");
            string extendedPath = Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "DefinitionInspector.Extended.cs");
            string inspectorPath = Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "DefinitionInspector.cs");
            string formatterPath = Path.Combine(TestProjectRoot, "src", "HumankindArena.Orchestrator", "Tools", "DefinitionInspectFormatter.cs");

            Assert(File.Exists(extendedPath), "DefinitionInspector.Extended.cs must exist.");
            string societyCode = StripCSharpComments(File.ReadAllText(societyPath));
            string extendedCode = StripCSharpComments(File.ReadAllText(extendedPath));
            string inspectorCode = StripCSharpComments(File.ReadAllText(inspectorPath));
            string formatterCode = StripCSharpComments(File.ReadAllText(formatterPath));

            // Dynamic agreement reflection (zero hardcoded 2-item switch).
            Assert(societyCode.Contains("DiplomaticAgreementHelper.GetAbilityFor", StringComparison.Ordinal) &&
                   societyCode.Contains("FiDiploAbilityFlagToCheck", StringComparison.Ordinal) &&
                   !societyCode.Contains("cCat == \"Information\" && rLv == 6", StringComparison.Ordinal) &&
                   !societyCode.Contains("cCat == \"Cultural\" && rLv == 5", StringComparison.Ordinal),
                "DefinitionInspector.Society.cs must dynamically resolve agreements via DiplomaticAgreementHelper + FlagToCheck without hardcoded 2-item switch.");
            Assert(!societyCode.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !societyCode.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                "DefinitionInspector.Society.cs must contain zero EffectMapper or LocalEmpire references.");

            // Extended DB resolvers + dynamic status + constructible metadata + zero EffectMapper/LocalEmpire/banned UI snapshots.
            foreach (string requiredToken in new[]
                     {
                         "UnitAbility", "BattleAbilityDefinition", "TerrainTypeDefinition", "BiomeDefinition",
                         "DiplomaticGrievanceType", "EraDefinition", "PollutionDefinition", "StrategicResourceDefinition",
                         "ResolveStatusDefinitionNameDynamic", "AddConstructibleMetadataGroup", "UnitSpawnType", "ProductionCostDefinition"
                     })
            {
                Assert(extendedCode.Contains(requiredToken, StringComparison.Ordinal),
                    $"DefinitionInspector.Extended.cs must implement `{requiredToken}`.");
            }
            Assert(!extendedCode.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !extendedCode.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                "DefinitionInspector.Extended.cs must contain zero EffectMapper or LocalEmpire references.");

            // UnitStats copied to SimpleEffectLines (not EffectLines) & in-range empty engine condition handled cleanly.
            Assert(inspectorCode.Contains("prepared.UnitStats.CopyTo(group, group.SimpleEffectLines);", StringComparison.Ordinal) &&
                   !inspectorCode.Contains("prepared.UnitStats.CopyTo(group, group.EffectLines);", StringComparison.Ordinal) &&
                   inspectorCode.Contains("inlineOrUnconditional", StringComparison.Ordinal) &&
                   !inspectorCode.Contains("(unresolved condition)", StringComparison.Ordinal),
                "DefinitionInspector.cs must route UnitStats to SimpleEffectLines and keep single-effect inline conditions in the base group.");

            // Hardcoded 7-item CanonicalKnownStatusNames removed from formatter.
            Assert(!formatterCode.Contains("CanonicalKnownStatusNames", StringComparison.Ordinal),
                "DefinitionInspectFormatter.cs must remove the hardcoded 7-item CanonicalKnownStatusNames list.");

            // Line caps: <=850 on DefinitionInspector.cs & .Society.cs, <=980 on Extended & Formatter.
            Assert(File.ReadAllLines(inspectorPath).Length <= 850, $"DefinitionInspector.cs exceeds 850 lines ({File.ReadAllLines(inspectorPath).Length}).");
            Assert(File.ReadAllLines(societyPath).Length <= 850, $"DefinitionInspector.Society.cs exceeds 850 lines ({File.ReadAllLines(societyPath).Length}).");
            Assert(File.ReadAllLines(extendedPath).Length <= 980, $"DefinitionInspector.Extended.cs exceeds 980 lines ({File.ReadAllLines(extendedPath).Length}).");
            Assert(File.ReadAllLines(formatterPath).Length <= 980, $"DefinitionInspectFormatter.cs exceeds 980 lines ({File.ReadAllLines(formatterPath).Length}).");
        });
    }
}
