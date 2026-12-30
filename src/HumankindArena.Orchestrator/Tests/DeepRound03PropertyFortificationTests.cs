using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunDeepRound03PropertyFortificationTests(Action<string, Action> Run)
    {
        Run("DeepR3-1: New PropertyBreakdown & FortificationBreakdown DTO fields default strictly to null and obey EmpirePreviewChecks.SafeResponse", () =>
        {
            var freshProp = new PropertyBreakdownPreviewDto();
            Assert(freshProp.CurrentValueExact == null &&
                   freshProp.LocalizedPropertyName == null &&
                   freshProp.IsEditableStockProperty == null &&
                   freshProp.LineHierarchy == null &&
                   freshProp.AvailablePropertyNames == null &&
                   freshProp.Lines != null && freshProp.Lines.Count == 0,
                "All new PropertyBreakdownPreviewDto fields must default strictly to null.");

            var freshHier = new PropertyBreakdownLineHierarchyDto();
            Assert(freshHier.IndentationLevel == null && freshHier.IsAggregateCategoryLine == null,
                "PropertyBreakdownLineHierarchyDto fields must default strictly to null.");

            var freshFort = new FortificationBreakdownPreviewDto();
            Assert(freshFort.SettlementFortificationExact == null &&
                   freshFort.SettlementFortificationLevel == null &&
                   freshFort.DistrictFortificationBonusExact == null &&
                   freshFort.DistrictFortificationHealthRatioExact == null &&
                   freshFort.Parts != null && freshFort.Parts.Count == 0,
                "All new FortificationBreakdownPreviewDto fields must default strictly to null.");

            const int seat = 1, turn = 360, frame = 1200;
            const ulong ownEmpire = 77UL, ownCity = 101UL, ownDistrict = 201UL;
            const string gameId = "g-dr3", loadId = "l-dr3";

            EmpireCompleteHumanView MakeView(int f) => new()
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = seat, EmpireGuid = ownEmpire, NumberOfMajorEmpires = 4,
                    GameId = gameId, LoadId = loadId, Turn = turn, SandboxFrame = f, IsAlive = true
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new()
                    {
                        SettlementGuid = ownCity, Name = "Assur", Status = "City", MainTerritoryIndex = 3,
                        Districts = new List<DistrictCompleteState>
                        {
                            new() { DistrictGuid = ownDistrict, DefinitionName = "Extension_Base_CityCenter", TileIndex = 10 }
                        }
                    }
                }
            };

            var before = MakeView(frame);
            var after = MakeView(frame + 1);

            var propReq = new NativeEmpireQueryRequest
            {
                Viewer = seat, GameId = gameId, LoadId = loadId, Turn = turn,
                Kind = EmpirePreviewChecks.PropertyBreakdownKind,
                EntityGuid = ownCity, PropertyName = "Fortification"
            };

            NativeEmpireQueryResponse ValidPropResp() => new()
            {
                Selection = propReq, SandboxFrame = frame + 1, Succeeded = true, RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = ownCity, PropertyName = "Fortification",
                    CurrentValueExact = 115m, LocalizedPropertyName = "Fortification", IsEditableStockProperty = false,
                    Lines = new List<NativeBreakdownLineDto>
                    {
                        new() { GainExact = 55m, BaseValue = "Standard", Line = "+55 Fortification base" },
                        new() { GainExact = 60m, BaseValue = "None", Line = "+60 Fortification from Infrastructures" },
                        new() { GainExact = 20m, BaseValue = "None", Line = "[Bulletpoint]+20 Fortification from Palisades" },
                        new() { GainExact = 40m, BaseValue = "None", Line = "[Bulletpoint]+40 Fortification from Stone Walls" }
                    },
                    LineHierarchy = new List<PropertyBreakdownLineHierarchyDto>
                    {
                        new() { IndentationLevel = 0, IsAggregateCategoryLine = false },
                        new() { IndentationLevel = 0, IsAggregateCategoryLine = true },
                        new() { IndentationLevel = 1, IsAggregateCategoryLine = false },
                        new() { IndentationLevel = 1, IsAggregateCategoryLine = false }
                    }
                }
            };

            Assert(EmpirePreviewChecks.SafeResponse(before, after, propReq, ValidPropResp()),
                "Valid PropertyBreakdown with new fields and 1:1 LineHierarchy must pass SafeResponse.");

            // Mismatched LineHierarchy length, null entry, and negative IndentationLevel must fail SafeResponse
            var badLen = ValidPropResp();
            badLen.PropertyBreakdown.LineHierarchy!.RemoveAt(0);
            Assert(!EmpirePreviewChecks.SafeResponse(before, after, propReq, badLen),
                "LineHierarchy with mismatched count must fail SafeResponse.");

            var nullHierRow = ValidPropResp();
            nullHierRow.PropertyBreakdown.LineHierarchy![1] = null!;
            Assert(!EmpirePreviewChecks.SafeResponse(before, after, propReq, nullHierRow),
                "LineHierarchy containing null entry must fail SafeResponse.");

            var negIndent = ValidPropResp();
            negIndent.PropertyBreakdown.LineHierarchy![2].IndentationLevel = -1;
            Assert(!EmpirePreviewChecks.SafeResponse(before, after, propReq, negIndent),
                "LineHierarchy with negative IndentationLevel must fail SafeResponse.");

            // UnknownPropertyName carrying live CurrentValueExact or LineHierarchy must fail SafeResponse
            var badUnknown = new NativeEmpireQueryResponse
            {
                Selection = propReq, SandboxFrame = frame + 1, Succeeded = false,
                RequestStatus = EmpirePreviewChecks.UnknownPropertyNameStatus,
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = ownCity, PropertyName = "Fortification",
                    CurrentValueExact = 115m,
                    AvailablePropertyNames = new List<string> { "Fortification" }
                }
            };
            Assert(!EmpirePreviewChecks.SafeResponse(before, after, propReq, badUnknown),
                "UnknownPropertyName carrying CurrentValueExact must fail SafeResponse.");

            // FortificationBreakdown with live header values (including native 0) passes SafeResponse
            var fortReq = new NativeEmpireQueryRequest
            {
                Viewer = seat, GameId = gameId, LoadId = loadId, Turn = turn,
                Kind = EmpirePreviewChecks.FortificationBreakdownKind,
                SettlementGuid = ownCity, DistrictGuid = ownDistrict
            };
            var fortResp = new NativeEmpireQueryResponse
            {
                Selection = fortReq, SandboxFrame = frame + 1, Succeeded = true, RequestStatus = "Completed",
                FortificationBreakdown = new FortificationBreakdownPreviewDto
                {
                    SettlementGuid = ownCity, DistrictGuid = ownDistrict,
                    SettlementFortificationExact = 115m, SettlementFortificationLevel = 3,
                    DistrictFortificationBonusExact = 0m, DistrictFortificationHealthRatioExact = 1m,
                    Parts = new List<FortificationBreakdownPartDto>
                    {
                        new() { GainExact = 115m, BaseValue = "Standard", SourceCategory = "City", SourceType = "None", NumberOfSources = 0 }
                    }
                }
            };
            Assert(EmpirePreviewChecks.SafeResponse(before, after, fortReq, fortResp),
                "Valid FortificationBreakdown with live header values must pass SafeResponse.");
        });

        Run("DeepR3-2: FormatPropertyBreakdown renders CurrentValueExact, LocalizedPropertyName, editable stock 0-line note, and aggregate vs indented child rows without double-counting", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 1, EmpireGuid = 77UL, GameId = "g", LoadId = "l", Turn = 360, SandboxFrame = 1200, IsAlive = true
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new() { SettlementGuid = 818UL, Name = "Assur", Status = "City", MainTerritoryIndex = 3 }
                }
            };

            // 1. Hierarchical breakdown (115 live value, parent +60 summarizing +20 and +40 children; must NOT print naive sum 175)
            string fortProp = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.PropertyBreakdownKind },
                SandboxFrame = 1200, Succeeded = true, RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = 818UL, PropertyName = "Fortification",
                    CurrentValueExact = 115m, LocalizedPropertyName = "<c=FFFFFF>Fortification</c>", IsEditableStockProperty = false,
                    Lines = new List<NativeBreakdownLineDto>
                    {
                        new() { GainExact = 55m, BaseValue = "Standard", Line = "+55 [Fortification] base" },
                        new() { GainExact = 60m, BaseValue = "None", Line = "+60 [Fortification] from Infrastructures" },
                        new() { GainExact = 20m, BaseValue = "None", Line = "[Bulletpoint]+20 [Fortification] from Palisades" },
                        new() { GainExact = 40m, BaseValue = "None", Line = "[Bulletpoint]+40 [Fortification] from Stone Walls" }
                    },
                    LineHierarchy = new List<PropertyBreakdownLineHierarchyDto>
                    {
                        new() { IndentationLevel = 0, IsAggregateCategoryLine = false },
                        new() { IndentationLevel = 0, IsAggregateCategoryLine = true },
                        new() { IndentationLevel = 1, IsAggregateCategoryLine = false },
                        new() { IndentationLevel = 1, IsAggregateCategoryLine = false }
                    }
                }
            });
            Assert(fortProp.Contains("LocalizedName=`Fortification`", StringComparison.Ordinal) &&
                   fortProp.Contains("CurrentValue = `115`", StringComparison.Ordinal) &&
                   fortProp.Contains("IsEditableStockProperty=`false`", StringComparison.Ordinal) &&
                   fortProp.Contains("- [Category Aggregate] `+60` | Base=`None` | +60 Fortification from Infrastructures", StringComparison.Ordinal) &&
                   fortProp.Contains("  - `+20` | Base=`None` | +20 Fortification from Palisades", StringComparison.Ordinal) &&
                   fortProp.Contains("  - `+40` | Base=`None` | +40 Fortification from Stone Walls", StringComparison.Ordinal) &&
                   !fortProp.Contains("175", StringComparison.Ordinal) &&
                   !fortProp.Contains("[Bulletpoint]", StringComparison.Ordinal) &&
                   !fortProp.Contains("<c=", StringComparison.Ordinal),
                $"Hierarchical FormatPropertyBreakdown mismatch:\n{fortProp}");

            // 2. Editable stock property with 0 breakdown lines (including native 0 value vs non-zero)
            string stockProp = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.PropertyBreakdownKind },
                SandboxFrame = 1200, Succeeded = true, RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = 818UL, PropertyName = "PublicOrderCurrent",
                    CurrentValueExact = 0m, LocalizedPropertyName = "Stability", IsEditableStockProperty = true,
                    Lines = new List<NativeBreakdownLineDto>()
                }
            });
            Assert(stockProp.Contains("LocalizedName=`Stability`", StringComparison.Ordinal) &&
                   stockProp.Contains("CurrentValue = `0`", StringComparison.Ordinal) &&
                   stockProp.Contains("IsEditableStockProperty=`true`", StringComparison.Ordinal) &&
                   stockProp.Contains("Editable stock property (no active modifier lines; current live value shown above)", StringComparison.Ordinal),
                $"Editable stock 0-line FormatPropertyBreakdown mismatch:\n{stockProp}");

            // 3. Unobserved CurrentValueExact renders `unknown` (never 0) and non-editable 0-line renders `- None`
            string nullProp = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.PropertyBreakdownKind },
                SandboxFrame = 1200, Succeeded = true, RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = 818UL, PropertyName = "CustomProp",
                    CurrentValueExact = null, LocalizedPropertyName = null, IsEditableStockProperty = false,
                    Lines = new List<NativeBreakdownLineDto>()
                }
            });
            Assert(nullProp.Contains("CurrentValue = `unknown`", StringComparison.Ordinal) &&
                   !nullProp.Contains("LocalizedName=", StringComparison.Ordinal) &&
                   !nullProp.Contains("Editable stock property", StringComparison.Ordinal) &&
                   nullProp.Contains("- None", StringComparison.Ordinal),
                $"Null-value non-editable FormatPropertyBreakdown mismatch:\n{nullProp}");
        });

        Run("DeepR3-3: FormatFortificationBreakdown renders authoritative live Settlement/District header values distinctly from null/0 alongside Parts", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 1, EmpireGuid = 77UL, GameId = "g", LoadId = "l", Turn = 360, SandboxFrame = 1200, IsAlive = true
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new() { SettlementGuid = 818UL, Name = "Assur", Status = "City", MainTerritoryIndex = 3 }
                }
            };

            string fort = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.FortificationBreakdownKind },
                SandboxFrame = 1200, Succeeded = true, RequestStatus = "Completed",
                FortificationBreakdown = new FortificationBreakdownPreviewDto
                {
                    SettlementGuid = 818UL, DistrictGuid = 820UL,
                    SettlementFortificationExact = 115m,
                    SettlementFortificationLevel = 3,
                    DistrictFortificationBonusExact = 20m,
                    DistrictFortificationHealthRatioExact = 0.75m,
                    Parts = new List<FortificationBreakdownPartDto>
                    {
                        new() { GainExact = 95m, BaseValue = "Standard", SourceCategory = "City", SourceType = "None", NumberOfSources = 0 },
                        new() { GainExact = 20m, BaseValue = "None", SourceCategory = "Extension", SourceType = "Extension", NumberOfSources = 1, SourceName = "Extension_Base_CityCenter" }
                    }
                }
            });
            Assert(fort.Contains("Settlement.Fortification=`115`", StringComparison.Ordinal) &&
                   fort.Contains("Settlement.FortificationLevel=`3`", StringComparison.Ordinal) &&
                   fort.Contains("District.FortificationBonus=`20`", StringComparison.Ordinal) &&
                   fort.Contains("District.FortificationHealthRatio=`0.75`", StringComparison.Ordinal) &&
                   fort.Contains("PartsTotal**: PartsSum=`115`", StringComparison.Ordinal),
                $"Fortification header formatting mismatch:\n{fort}");

            // Native 0 vs null distinction
            string fortZeroAndNull = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.FortificationBreakdownKind },
                SandboxFrame = 1200, Succeeded = true, RequestStatus = "Completed",
                FortificationBreakdown = new FortificationBreakdownPreviewDto
                {
                    SettlementGuid = 818UL, DistrictGuid = 820UL,
                    SettlementFortificationExact = 0m,
                    SettlementFortificationLevel = 0,
                    DistrictFortificationBonusExact = null,
                    DistrictFortificationHealthRatioExact = 0m
                }
            });
            Assert(fortZeroAndNull.Contains("Settlement.Fortification=`0`", StringComparison.Ordinal) &&
                   fortZeroAndNull.Contains("Settlement.FortificationLevel=`0`", StringComparison.Ordinal) &&
                   fortZeroAndNull.Contains("District.FortificationBonus=`unknown`", StringComparison.Ordinal) &&
                   fortZeroAndNull.Contains("District.FortificationHealthRatio=`0`", StringComparison.Ordinal),
                $"Fortification native-0 vs null formatting mismatch:\n{fortZeroAndNull}");
        });

        Run("DeepR3-4: Source contracts verify displayed UIMapper and scoped property lookups with ZERO hardcoded Stability/PublicOrderTarget aliases or forbidden refs", () =>
        {
            string detailsSrc = V065Code("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.PropertyDetails.cs");
            string extSrc = V065Code("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs");

            Assert(detailsSrc.Contains("using Math = System.Math;", StringComparison.Ordinal) &&
                   detailsSrc.Contains("Databases.GetDatabase<UIMapper>(false)", StringComparison.Ordinal) &&
                   detailsSrc.Contains("LocalizationResolver.LocalizeKey", StringComparison.Ordinal) &&
                   detailsSrc.Contains("Databases.CurrentRevision", StringComparison.Ordinal) &&
                   detailsSrc.Contains("TryGetPropertyValue", StringComparison.Ordinal) &&
                   !detailsSrc.Contains("GetFields(", StringComparison.Ordinal) &&
                   !detailsSrc.Contains("GetEntityEditablePropertySet", StringComparison.Ordinal) &&
                   detailsSrc.Contains("BuildPropertyBreakdownLineHierarchy", StringComparison.Ordinal) &&
                   detailsSrc.Contains("TryReadLiveFortificationHeader", StringComparison.Ordinal) &&
                   detailsSrc.Contains("LiveCanInspectFortification", StringComparison.Ordinal),
                "EmpireAndSocietyPreviews.PropertyDetails.cs must use live UIMapper, scoped TryGetPropertyValue, line hierarchy, and FoW-gated fortification header reads.");

            foreach (string forbidden in new[] { "Stability", "PublicOrderTarget", "PublicOrderCurrent", "EffectMapper", "LocalEmpire", "DefinitionInspector" })
            {
                Assert(!detailsSrc.Contains(forbidden, StringComparison.Ordinal),
                    $"EmpireAndSocietyPreviews.PropertyDetails.cs must NOT contain hardcoded/forbidden token `{forbidden}`.");
                Assert(!extSrc.Contains(forbidden, StringComparison.Ordinal),
                    $"EmpireAndSocietyPreviews.Extended.cs must NOT contain hardcoded/forbidden token `{forbidden}`.");
            }

            Assert(extSrc.Contains("TryReadLivePropertyDetails", StringComparison.Ordinal) &&
                   extSrc.Contains("BuildPropertyBreakdownLineHierarchy", StringComparison.Ordinal) &&
                   extSrc.Contains("PlayerPropertyCatalog.Read", StringComparison.Ordinal) &&
                   extSrc.Contains("catalog.Resolve(", StringComparison.Ordinal) &&
                   !extSrc.Contains("TryBuildMatchedPropertyCandidate", StringComparison.Ordinal) &&
                   !extSrc.Contains("CompareMatchedPropertyCandidate", StringComparison.Ordinal) &&
                   extSrc.Contains("TryReadFortificationHeaderInScope", StringComparison.Ordinal),
                "EmpireAndSocietyPreviews.Extended.cs must wire PropertyDetails helpers for property_breakdown and fortification_breakdown.");
        });

        Run("DeepR3-5: All Round 3 owned/created .cs files stay strictly within <= 980 (and Cycle5B <= 900) line caps", () =>
        {
            (string Path, int Cap)[] caps =
            {
                ("src/HumankindArena.Contracts/NativeEmpirePreviewModels.Extended.cs", 900),
                ("src/PlayerScope/BridgeGuard/EmpirePreviewChecks.Extended.cs", 900),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs", 900),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.PropertyDetails.cs", 980),
                ("src/HumankindArena.CliHost/Panels/NativeEmpirePreviewPanels.Extended.cs", 900),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound03PropertyFortificationTests.cs", 980)
            };
            foreach (var (rel, cap) in caps)
            {
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (cap {cap}).");
            }
        });
    }
}
