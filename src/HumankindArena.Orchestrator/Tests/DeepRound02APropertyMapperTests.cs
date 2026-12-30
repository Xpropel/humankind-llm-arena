using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunDeepRound02APropertyMapperTests(Action<string, Action> Run)
    {
        Run("DeepR2A-1: PropertyTitleProvider registration contract keeps EffectMapper strictly out of Orders/ while wiring static PropertyMapper DB at startup", () =>
        {
            string accessCode = V065Code("src/HumankindLLMBridge/EffectMapperAccess.cs");
            Assert(accessCode.Contains("internal static Dictionary<string, string> GetPropertyDisplayTitles()", StringComparison.Ordinal) &&
                   accessCode.Contains("Databases.GetDatabase<PropertyMapper>(false)", StringComparison.Ordinal) &&
                   accessCode.Contains("pm.Localization", StringComparison.Ordinal) &&
                   accessCode.Contains("LocalizationResolver.LocalizeKey", StringComparison.Ordinal) &&
                   accessCode.Contains("LocalizationResolver.GetCurrentLanguage()", StringComparison.Ordinal) &&
                   accessCode.Contains("Databases.CurrentRevision", StringComparison.Ordinal),
                "EffectMapperAccess.cs must implement cached static PropertyMapper DB display-title lookup.");

            foreach (string alias in new[] { "Stability", "PublicOrderTarget", "PublicOrderCurrent" })
            {
                Assert(!accessCode.Contains(alias, StringComparison.Ordinal),
                    $"EffectMapperAccess.cs must NOT contain hardcoded property alias `{alias}`.");
            }

            string httpCode = V065Code("src/HumankindLLMBridge/BridgeHttpServer.cs");
            int regIdx = httpCode.IndexOf("PropertyTitleProvider.Register(EffectMapperAccess.GetPropertyDisplayTitles);", StringComparison.Ordinal);
            int listenIdx = httpCode.IndexOf("_listener.Start();", StringComparison.Ordinal);
            Assert(regIdx > 0 && listenIdx > regIdx,
                "BridgeHttpServer.Start() must register EffectMapperAccess.GetPropertyDisplayTitles into PropertyTitleProvider before accepting HTTP requests.");

            string detailsCode = V065Code("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.PropertyDetails.cs");
            int primaryIdx = detailsCode.IndexOf("PropertyTitleProvider.GetPrimaryTitles()", StringComparison.Ordinal);
            int uiFallbackIdx = detailsCode.IndexOf("Databases.GetDatabase<UIMapper>(false)", StringComparison.Ordinal);
            Assert(detailsCode.Contains("internal static class PropertyTitleProvider", StringComparison.Ordinal) &&
                   primaryIdx > 0 && uiFallbackIdx > primaryIdx &&
                   detailsCode.Contains("if (map.ContainsKey(key)) continue;", StringComparison.Ordinal),
                "EmpireAndSocietyPreviews.PropertyDetails.cs must query PropertyTitleProvider first and fall back to UIMapper only for missing keys.");

            var ordersFiles = V065SourceFiles(new[] { "src/HumankindLLMBridge/Orders" }, excludeTests: false);
            Assert(ordersFiles.Count > 0, "Expected Bridge Orders/*.cs files.");
            foreach (string path in ordersFiles)
            {
                string code = StripCSharpComments(File.ReadAllText(path));
                Assert(!code.Contains("EffectMapper", StringComparison.Ordinal),
                    $"Bridge Orders file `{Path.GetFileName(path)}` must NOT reference EffectMapper.");
            }

            var extractionFiles = V065SourceFiles(new[] { "src/HumankindLLMBridge/Extractors" }, excludeTests: false);
            extractionFiles.Add(Path.Combine(V065RepoRoot, "src", "HumankindLLMBridge", "SnapshotSyncHook.cs"));
            foreach (string path in extractionFiles)
            {
                string code = StripCSharpComments(File.ReadAllText(path));
                Assert(!code.Contains("EffectMapper", StringComparison.Ordinal) &&
                       !code.Contains("PropertyMapper", StringComparison.Ordinal),
                    $"Per-turn extraction file `{Path.GetFileName(path)}` must never reference EffectMapper or PropertyMapper.");
            }
        });

        RunPlayerProperty19Tests(Run);
        Run("DeepR2A-2: A unique UI title resolves without consulting private values or active modifiers", () =>
        {
            var v=BuildBaseEra1View();
            var c=v.Settlements[0];c.StabilityTarget=0;c.Fortification=5;
            var catalog=PlayerPropertyCatalog.Read(v,c.SettlementGuid);
            var titles=new Dictionary<string,string> {
                ["PublicOrderTarget"]="Stability",["PrivateEmpireStatistic"]="Stability",["Fortification"]="Defenses"};
            string? Title(string name)=>titles.GetValueOrDefault(name);
            Assert(catalog.Resolve("Stability",null,Title)=="PublicOrderTarget" &&
                catalog.Resolve("stability",null,Title)=="PublicOrderTarget" &&
                catalog.Resolve("Stab",null,Title)==null && catalog.Resolve("PrivateEmpireStatistic",null,Title)==null,
                "Partial, private or missing UI evidence exposed a property.");
            titles["Fortification"]="Stability";
            Assert(catalog.Resolve("Stability",null,Title)==null,"Ambiguous display title silently selected a property.");
        });

        Run("DeepR2A-3: FormatPropertyBreakdown explains Base=Surplus (ForceMax) / Base=Deficit (ForceMin) & FormatFortificationBreakdown links Category=City to <cityId>:prop:Fortification", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 1, EmpireGuid = 77UL, GameId = "g-r2a", LoadId = "l-r2a", Turn = 356, SandboxFrame = 950, IsAlive = true
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new() { SettlementGuid = 818UL, Name = "Assur", Status = "City", MainTerritoryIndex = 3 }
                }
            };

            // (a) Base=Surplus -> ForceMax cap clamp note + exact Cycle6-10 line intact.
            string surplusText = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.PropertyBreakdownKind },
                SandboxFrame = 950, Succeeded = true, RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = 818UL, PropertyName = "PublicOrderTarget",
                    CurrentValueExact = 100m, LocalizedPropertyName = "Stability", IsEditableStockProperty = false,
                    Lines = new List<NativeBreakdownLineDto>
                    {
                        new() { GainExact = -838m, BaseValue = "Surplus", Line = "" },
                        new() { GainExact = -571m, BaseValue = "None", Line = "-571 Stability from District" }
                    }
                }
            });
            Assert(surplusText.Contains("- `-838` | Base=`Surplus` | (Surplus aggregate line; engine provides no text label)", StringComparison.Ordinal) &&
                   surplusText.Contains("Base=Surplus", StringComparison.Ordinal) &&
                   surplusText.Contains("ForceMax", StringComparison.Ordinal) &&
                   surplusText.Contains("property maximum", StringComparison.Ordinal) &&
                   !surplusText.Contains("ForceMin", StringComparison.Ordinal),
                $"Base=Surplus explanation mismatch:\n{surplusText}");

            // (b) Base=Deficit -> ForceMin floor clamp note.
            string deficitText = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.PropertyBreakdownKind },
                SandboxFrame = 950, Succeeded = true, RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = 818UL, PropertyName = "PublicOrderTarget",
                    CurrentValueExact = 0m, LocalizedPropertyName = "Stability", IsEditableStockProperty = false,
                    Lines = new List<NativeBreakdownLineDto>
                    {
                        new() { GainExact = 42m, BaseValue = "Deficit", Line = "" },
                        new() { GainExact = -42m, BaseValue = "None", Line = "-42 Stability from District" }
                    }
                }
            });
            Assert(deficitText.Contains("- `+42` | Base=`Deficit` | (Deficit aggregate line; engine provides no text label)", StringComparison.Ordinal) &&
                   deficitText.Contains("Base=Deficit", StringComparison.Ordinal) &&
                   deficitText.Contains("ForceMin", StringComparison.Ordinal) &&
                   deficitText.Contains("property minimum", StringComparison.Ordinal) &&
                   !deficitText.Contains("ForceMax", StringComparison.Ordinal),
                $"Base=Deficit explanation mismatch:\n{deficitText}");

            // (c) Normal lines without Surplus/Deficit emit neither clamp note.
            string normalText = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.PropertyBreakdownKind },
                SandboxFrame = 950, Succeeded = true, RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = 818UL, PropertyName = "Fortification",
                    CurrentValueExact = 95m, LocalizedPropertyName = "Fortification", IsEditableStockProperty = false,
                    Lines = new List<NativeBreakdownLineDto>
                    {
                        new() { GainExact = 95m, BaseValue = "Standard", Line = "+95 Fortification base" }
                    }
                }
            });
            Assert(!normalText.Contains("ForceMax", StringComparison.Ordinal) &&
                   !normalText.Contains("ForceMin", StringComparison.Ordinal),
                $"Normal breakdown must not emit Surplus/Deficit clamp notes:\n{normalText}");

            // (d) Fortification Category=City clarifies aggregate scope & points to 818:prop:Fortification while keeping Cycle6-10 exact line.
            string fortText = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.FortificationBreakdownKind },
                SandboxFrame = 950, Succeeded = true, RequestStatus = "Completed",
                FortificationBreakdown = new FortificationBreakdownPreviewDto
                {
                    SettlementGuid = 818UL, DistrictGuid = 820UL,
                    SettlementFortificationExact = 95m, SettlementFortificationLevel = 3,
                    DistrictFortificationBonusExact = 20m, DistrictFortificationHealthRatioExact = 1m,
                    Parts = new List<FortificationBreakdownPartDto>
                    {
                        new() { GainExact = 95m, BaseValue = "Standard", SourceCategory = "City", SourceType = "None", NumberOfSources = 0 },
                        new() { GainExact = 20m, BaseValue = "None", SourceCategory = "Extension", SourceType = "Extension", NumberOfSources = 1, SourceName = "Extension_Base_CityCenter" }
                    }
                }
            });
            Assert(fortText.Contains("- `+95` | Base=`Standard` | Category=`City` (aggregate fortification part; engine reports no sub-source)", StringComparison.Ordinal) &&
                   fortText.Contains("Category=City", StringComparison.Ordinal) &&
                   fortText.Contains("818:prop:Fortification", StringComparison.Ordinal),
                $"Fortification Category=City cross-reference mismatch:\n{fortText}");

            // (e) Fortification without Category=City omits the City cross-reference note.
            string fortNoCity = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.FortificationBreakdownKind },
                SandboxFrame = 950, Succeeded = true, RequestStatus = "Completed",
                FortificationBreakdown = new FortificationBreakdownPreviewDto
                {
                    SettlementGuid = 818UL, DistrictGuid = 820UL,
                    Parts = new List<FortificationBreakdownPartDto>
                    {
                        new() { GainExact = 20m, BaseValue = "None", SourceCategory = "Extension", SourceType = "Extension", NumberOfSources = 1, SourceName = "Extension_Base_CityCenter" }
                    }
                }
            });
            Assert(!fortNoCity.Contains("818:prop:Fortification", StringComparison.Ordinal),
                $"Fortification without Category=City must not emit City cross-reference:\n{fortNoCity}");
        });

        Run("DeepR2A-4: All Round 2A owned/created .cs files stay strictly within <= 980 (and tighter <= 900) line caps", () =>
        {
            (string Path, int Cap)[] caps =
            {
                ("src/HumankindLLMBridge/EffectMapperAccess.cs", 980),
                ("src/HumankindLLMBridge/BridgeHttpServer.cs", 980),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.PropertyDetails.cs", 980),
                ("src/HumankindArena.CliHost/Panels/NativeEmpirePreviewPanels.Extended.cs", 900),
                ("src/HumankindArena.Orchestrator/Tools/LiveEmpirePreviewPanel.cs", 900),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound03PropertyFortificationTests.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound02APropertyMapperTests.cs", 980)
            };
            foreach (var (rel, cap) in caps)
            {
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (cap {cap}).");
            }
        });
    }
}
