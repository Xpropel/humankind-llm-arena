using System.Reflection;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCycle6RealPanelPolishTests(Action<string, Action> Run)
    {
        Run("Cycle6-1: SnapshotSyncHook.CloneWithoutHexes preserves every EmpireCompleteHumanView property (incl. LateWarTelemetry, LateSocietyEconomy, RenameChoices)", () =>
        {
            string src = V065Code("src/HumankindLLMBridge/SnapshotSyncHook.cs");
            int start = src.IndexOf("CloneWithoutHexes(EmpireCompleteHumanView", StringComparison.Ordinal);
            Assert(start >= 0, "CloneWithoutHexes method not found in SnapshotSyncHook.cs");
            int end = src.IndexOf("Patch_RunPostSynchronizationPasses", start, StringComparison.Ordinal);
            Assert(end > start, "CloneWithoutHexes end marker not found");
            string body = src[start..end];

            foreach (var prop in typeof(EmpireCompleteHumanView).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert(body.Contains(prop.Name + " =", StringComparison.Ordinal) ||
                       body.Contains(prop.Name + "=", StringComparison.Ordinal),
                    $"SnapshotSyncHook.CloneWithoutHexes must preserve EmpireCompleteHumanView.{prop.Name}");
            }
        });

        Run("Cycle6-2: LateWarTelemetryExtractor.ExtractDistrictCombatDetails ignores unfortified zero-health districts", () =>
        {
            string src = V065Code("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs");
            Assert(src.Contains("fortHealthExact.Value > 0m && fortHealthExact.Value < 1m", StringComparison.Ordinal),
                "ExtractDistrictCombatDetails must require FortificationHealthRatioExact > 0m && < 1m so unfortified districts (FortBonus=0, FortHP=0) are excluded.");
        });

        Run("Cycle6-3: Property suggestions expose all observed UI bindings without scanning private modifier rows", () =>
        {
            string src = V065Code("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs");
            Assert(src.Contains("AvailablePropertyNames = catalog.Options()", StringComparison.Ordinal) &&
                   !src.Contains("MaxAvailablePropertyNames", StringComparison.Ordinal) &&
                   !src.Contains("FiBaseEntityModifiers", StringComparison.Ordinal) &&
                   !src.Contains("FiBaseEntityProperties", StringComparison.Ordinal) &&
                   !src.Contains("FiLocalPropRawValue", StringComparison.Ordinal),
                "Property suggestions must have no entity-wide value probe or numeric cutoff.");
        });

        Run("Cycle6-4: NativeExtrasChecks accepts both short ability names and DiplomaticAbility_-prefixed names", () =>
        {
            var catalog = new List<AgreementCatalogEntry>{new(){Category="Economical",Level=5,Ability="CheapTrade"}};
            Assert(NativeExtrasChecks.TryResolveAgreementPair(catalog,null, null, "CheapTrade", out string cat1, out int lv1, out string name1) &&
                   cat1 == "Economical" && lv1 > 0 && name1 == "CheapTrade",
                "Expected short ability name CheapTrade to resolve.");
            Assert(NativeExtrasChecks.TryResolveAgreementPair(catalog,null, null, "DiplomaticAbility_CheapTrade", out string cat2, out int lv2, out string name2) &&
                   cat2 == "Economical" && lv2 == lv1 && name2 == "CheapTrade",
                "Expected DiplomaticAbility_CheapTrade prefix to strip cleanly and resolve identically.");
        });

        Run("Cycle6-5: LiveLateTelemetryPanel paginates oversized late_war panels via ReadSelection (32KB slices)", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.Turn = 356;
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0,
                Turn = 356,
                OwnArmyStatuses = new List<EntityActiveStatusesDto>()
            };
            for (int i = 1; i <= 450; i++)
            {
                view.LateWarTelemetry.OwnArmyStatuses.Add(new EntityActiveStatusesDto
                {
                    EntityGuid = (ulong)(9000 + i),
                    EntityKind = "Unit",
                    Statuses = new List<ActiveStatusDto>
                    {
                        new()
                        {
                            DefinitionName = "Status_Unit_StartedAlliedTerritory",
                            LocalizedName = "Supplied",
                            CategoryName = "StatusCategory_Unit_StartedAlliedTerritory",
                            State = "Active",
                            RemainingTurns = 2147483647,
                            InitialDuration = 2147483647,
                            TurnWhenApplied = 300
                        }
                    }
                });
            }

            var p1 = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war", null);
            Assert(p1.Succeeded &&
                   p1.Feedback.StartsWith("[Panel page 1/", StringComparison.Ordinal) &&
                   p1.Feedback.Length <= 32500 &&
                   !p1.Feedback.Contains("Cat=StatusCategory_Unit_StartedAlliedTerritory", StringComparison.Ordinal),
                $"Expected paginated <=32KB late_war page 1 without redundant raw StatusCategory when localized; len={p1.Feedback.Length}, head={p1.Feedback[..Math.Min(180, p1.Feedback.Length)]}");

            var p2 = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war", "2");
            Assert(p2.Succeeded && p2.Feedback.StartsWith("[Panel page 2/", StringComparison.Ordinal),
                $"Expected valid page 2 for oversized late_war panel: {p2.Feedback[..Math.Min(120, p2.Feedback.Length)]}");
        });

        Run("Cycle6-6: LateWarTelemetryPanels omits meaningless '0' parameter on InfluenceEvent logs and shows localized status cleanly", () =>
        {
            var data = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 1,
                DiplomaticExhaustionAndLogs = new List<BilateralWarExhaustionDto>
                {
                    new()
                    {
                        OtherEmpireIndex = 2,
                        NumberOfTurnsBeforeCanProposeAgain = 0,
                        RecentLogEntries = new List<DiplomaticLogEntryDto>
                        {
                            new()
                            {
                                TurnNumber = 354,
                                InitiatorEmpireIndex = 1,
                                LogEntryType = "InfluenceEvent",
                                DiplomaticParameter = 0,
                                InfluenceType = "RefreshOrCreateGrievance",
                                InitiatorMoralDeltaExact = 5m,
                                OtherMoralDeltaExact = 0m
                            }
                        }
                    }
                }
            };
            var sb = new StringBuilder();
            LateWarTelemetryPanels.AppendDiplomaticExhaustionAndLogs(sb, data, 2);
            string rendered = sb.ToString();
            Assert(rendered.Contains("`InfluenceEvent`(`RefreshOrCreateGrievance`)", StringComparison.Ordinal) &&
                   !rendered.Contains("`InfluenceEvent`(`0`,", StringComparison.Ordinal),
                $"Expected clean InfluenceEvent log without redundant '0':\n{rendered}");
        });

        Run("Cycle6-7: CurrentRulesPanel inlines SubmissionCost RPN formula and labels modifier-free stability brackets explicitly", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.Turn = 356;
            var rules = new MatchRulesSnapshotDto
            {
                GameId = "g",
                DiplomacyAndWarScore = new DiplomacyAndWarScoreRulesDto
                {
                    IsVassalizationDisabled = false,
                    AllOutWarPenaltyNotificationReminderCycle = 5,
                    SubmissionCostRpnName = "SubmissionCost"
                },
                StabilityAndRevolution = new StabilityAndRevolutionRulesDto
                {
                    EmpireStabilityBrackets = new List<StabilityBracketRuleDto>
                    {
                        new()
                        {
                            DefinitionName = "EmpireStability_Stable",
                            RangeMin = 30, RangeMinType = "Inclusive",
                            RangeMax = 90, RangeMaxType = "Inclusive",
                            DescriptorNames = new List<string> { "Effect_EmpireBonus_EmpireStability_Stable" },
                            DescriptorLines = new List<string>()
                        }
                    }
                },
                Formulas = new Dictionary<string, LiveRpnFormulaDto>
                {
                    ["SubmissionCost"] = new()
                    {
                        Key = "SubmissionCost",
                        InfixFormula = "(Target.CityTerritoryCount + VassalCityTerritoryCount + Target.OccupiedCityTerritoryCount) * 25 / 2"
                    }
                }
            };
            string diplo = CurrentRulesPanel.Format(view, rules, null, "diplomacy");
            Assert(diplo.Contains("SubmissionCostRpn: SubmissionCost = (Target.CityTerritoryCount + VassalCityTerritoryCount + Target.OccupiedCityTerritoryCount) * 25 / 2", StringComparison.Ordinal),
                $"Expected inlined SubmissionCost formula in rules/diplomacy:\n{diplo}");

            string stab = CurrentRulesPanel.Format(view, rules, null, "stability");
            Assert(stab.Contains("no active property modifiers (Effect_EmpireBonus_EmpireStability_Stable)", StringComparison.Ordinal),
                $"Expected explicit modifier-free stability bracket text:\n{stab}");
        });

        Run("Cycle6-8: LateSocietyEconomyExtractor resolves pollution status category via UIMapper and LateSocietyEconomyPanels cleans icon markup & annotates non-embassy agreements", () =>
        {
            string socExt = V065Code("src/HumankindLLMBridge/Extractors/LateSocietyEconomyExtractor.cs");
            Assert(socExt.Contains("ResolveStatusCategoryTitle", StringComparison.Ordinal) &&
                   socExt.Contains("Databases.GetDatabase<UIMapper>(false)", StringComparison.Ordinal),
                "LateSocietyEconomyExtractor must resolve AtmosphericPollutionStatusCategoryName via UIMapper.Title.");

            var view = BuildBaseEra1View();
            string sci = LateSocietyEconomyPanels.FormatExtraQuery(view, new NativeExtraQueryResponse
            {
                Selection = new NativeExtraQueryRequest { Kind = NativeExtrasChecks.DiplomaticAbilityKind },
                SandboxFrame = 50, Succeeded = true, RequestStatus = "Completed",
                DiplomaticAbility = new DiplomaticAbilityEffectPreviewDto
                {
                    AgreementCategory = "Information", AgreementLevel = 6, AgreementLevelName = "ScientificAgreement",
                    EffectLines = new List<string> { "+5% [ScienceColored] Science on Empire" }
                }
            });
            Assert(sci.Contains("+5% Science on Empire", StringComparison.Ordinal) &&
                   !sci.Contains("[ScienceColored]", StringComparison.Ordinal) &&
                   !sci.Contains("No per-embassy simulation descriptor", StringComparison.Ordinal),
                $"Expected clean icon-free ScientificAgreement effect line:\n{sci}");

            string cheap = LateSocietyEconomyPanels.FormatExtraQuery(view, new NativeExtraQueryResponse
            {
                Selection = new NativeExtraQueryRequest { Kind = NativeExtrasChecks.DiplomaticAbilityKind },
                SandboxFrame = 50, Succeeded = true, RequestStatus = "Completed",
                DiplomaticAbility = new DiplomaticAbilityEffectPreviewDto
                {
                    AgreementCategory = "Economical", AgreementLevel = 5, AgreementLevelName = "CheapTrade"
                }
            });
            Assert(cheap.Contains("No per-embassy simulation descriptor", StringComparison.Ordinal) &&
                   cheap.Contains("view_panel(tab=\"rules\", targetId=\"diplomacy\")", StringComparison.Ordinal),
                $"Expected honest cross-reference note for non-embassy CheapTrade agreement:\n{cheap}");
        });

        Run("Cycle6-9: Post-read FillOutputEvaluation main-thread lambdas avoid 0ms-mutex Current() contention while keeping MatchesLoad & FinalizeResponse guards", () =>
        {
            string extras = V065Code("src/HumankindLLMBridge/Orders/NativeExtrasPreviews.cs");
            string units = V065Code("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Units.cs");
            Assert(!extras.Contains("if (!Current()) return;", StringComparison.Ordinal) &&
                   extras.Contains("ReadWithTransientRetry(req, turn, q.LoadId, Current", StringComparison.Ordinal) &&
                   extras.Contains("FinalizeExtraPreview(", StringComparison.Ordinal),
                "NativeExtrasPreviews must rely on ReadWithTransientRetry + FinalizeExtraPreview rather than unretried 0ms CityRead.Locked inside FillOutputEvaluation.");
            Assert(!units.Contains("if (!Current()) return;", StringComparison.Ordinal) &&
                   units.Contains("FinalizeResponse(", StringComparison.Ordinal),
                "EmpireAndSocietyPreviews.Units must rely on ReadWithTransientRetry + FinalizeResponse rather than unretried 0ms CityRead.Locked inside FillOutputEvaluation.");
        });

        Run("Cycle6-10: NativeEmpirePreviewPanels labels engine-empty Surplus and City aggregate fortification lines clearly without bare 'unknown' clutter", () =>
        {
            var view = BuildBaseEra1View();
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 818UL, Name = "Assur", Status = "City" });

            string pb = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.PropertyBreakdownKind },
                SandboxFrame = 50, Succeeded = true, RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = 818UL, PropertyName = "PublicOrderTarget",
                    Lines = new List<NativeBreakdownLineDto>
                    {
                        new() { GainExact = -838m, BaseValue = "Surplus", Line = "" },
                        new() { GainExact = -571m, BaseValue = "None", Line = "-571 Stability from District" }
                    }
                }
            });
            Assert(pb.Contains("- `-838` | Base=`Surplus` | (Surplus aggregate line; engine provides no text label)", StringComparison.Ordinal) &&
                   !pb.Contains("Base=`Surplus` | unknown", StringComparison.Ordinal),
                $"Expected explicit Surplus aggregate label:\n{pb}");

            string fort = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.FortificationBreakdownKind },
                SandboxFrame = 50, Succeeded = true, RequestStatus = "Completed",
                FortificationBreakdown = new FortificationBreakdownPreviewDto
                {
                    SettlementGuid = 818UL, DistrictGuid = 820UL,
                    Parts = new List<FortificationBreakdownPartDto>
                    {
                        new() { GainExact = 95m, BaseValue = "Standard", SourceCategory = "City", SourceType = "None", NumberOfSources = 0 },
                        new() { GainExact = 20m, BaseValue = "None", SourceCategory = "Extension", SourceType = "Extension", NumberOfSources = 1, SourceName = "Extension_Base_CityCenter" }
                    }
                }
            });
            Assert(fort.Contains("- `+95` | Base=`Standard` | Category=`City` (aggregate fortification part; engine reports no sub-source)", StringComparison.Ordinal) &&
                   fort.Contains("Source=Extension_Base_CityCenter", StringComparison.Ordinal) &&
                   !fort.Contains("Property=`unknown`", StringComparison.Ordinal),
                $"Expected clean fortification aggregate & named source lines without Property=unknown:\n{fort}");
        });
    }
}
