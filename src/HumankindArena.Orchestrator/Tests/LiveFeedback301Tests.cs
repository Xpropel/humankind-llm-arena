using System;
using System.Collections.Generic;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static class LiveFeedback301Tests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static EmpireCompleteHumanView BuildBaseView(string bridgeVersion = "0.6.20") => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 1,
            EmpireGuid = 9001UL,
            Turn = 62,
            SandboxFrame = 120,
            BridgeVersion = bridgeVersion,
            GameId = "g-301",
            LoadId = "l-301",
            IsAlive = true
        },
        Economy = new EconomyAndResourcesState(),
        CultureAndCivics = new CultureAndCivicsState
        {
            OsmosisListComplete = true,
            CivicEffectsPopulatedByBridge = true
        }
    };

    private static SettlementCompleteState BuildCity(ulong guid, bool includeFoodProduced = true) => new()
    {
        SettlementGuid = guid,
        Name = "Harappa",
        Status = "City",
        GrowthNet = includeFoodProduced ? 42f : null,
        FoodProduced = includeFoodProduced ? 110f : null,
        FoodBreakdown = new List<PropertyBreakdownLineDto>
        {
            new() { Label = "GameEffect_Settlement", Gain = 42f, GainExact = 42m }
        },
        ProcessionAction = new SettlementActionDto
        {
            ActionName = "Procession",
            IsAvailable = true,
            MoneyCost = 750f,
            MoneyCostExact = 750m,
            CurrencyType = "Money",
            FailureFlags = "None",
            EffectDurationTurns = 2,
            EffectIsPermanent = false,
            StatusDefinitionName = "Status_Settlement_Procession",
            UnlockSource = "CivicDefinition|Civics_Religion01|Civics_Religion01_Choice01",
            UnlockRequirement = "Civics_Religion01"
        },
        InquisitionAction = new SettlementActionDto
        {
            ActionName = "Inquisition",
            IsAvailable = false,
            PopulationCost = 1f,
            PopulationCostExact = 1m,
            CurrencyType = "Population",
            FailureFlags = "ActionLocked",
            EffectDurationTurns = 1,
            EffectIsPermanent = false,
            StatusDefinitionName = "Status_Settlement_Inquisition",
            UnlockSource = "CivicDefinition|Civics_Religion03|Civics_Religion03_Choice01",
            UnlockRequirement = "Civics_Religion03"
        }
    };

    internal static void Register(Action<string, Action> run)
    {
        run("R301 food growth breakdown points to native GrowthNet:FoodProduced when catalog admits it", () =>
        {
            var view = BuildBaseView();
            var city = BuildCity(2318UL, includeFoodProduced: true);
            view.Settlements.Add(city);

            string label = EnginePanelInspector.FormatFoodGrowthBreakdownLabel(view, city);
            Check(label.Contains("FoodProduced [Tile/Job, Infrastructure & Civic Food modifiers]", StringComparison.Ordinal) &&
                  label.Contains("property_breakdown:2318:GrowthNet:FoodProduced", StringComparison.Ordinal),
                $"Expected FoodProduced breakdown pointer, got: {label}");
            Check(LiveEmpirePreviewPanel.TryParseSelector("cities", "property_breakdown:2318:GrowthNet:FoodProduced", out var req) &&
                  req != null && req.EntityGuid == 2318UL && req.PropertyName == "GrowthNet" && req.SubPropertyName == "FoodProduced",
                "Emitted GrowthNet:FoodProduced selector must parse cleanly in LiveEmpirePreviewPanel.");

            string panel = EnginePanelInspector.InspectPanel(view, "cities", "2318");
            Check(panel.Contains("property_breakdown:2318:GrowthNet:FoodProduced", StringComparison.Ordinal),
                "Cities detail panel must include the native GrowthNet:FoodProduced selector.");
        });

        run("R301 food growth breakdown omits property pointer when FoodProduced is absent or legacy", () =>
        {
            var missingFood = BuildBaseView();
            var cityNoFood = BuildCity(2318UL, includeFoodProduced: false);
            missingFood.Settlements.Add(cityNoFood);
            string labelMissing = EnginePanelInspector.FormatFoodGrowthBreakdownLabel(missingFood, cityNoFood);
            Check(!labelMissing.Contains("property_breakdown:", StringComparison.Ordinal),
                $"Must omit property_breakdown pointer when FoodProduced is unrecorded: {labelMissing}");

            var legacyView = BuildBaseView("0.6.18");
            var legacyCity = BuildCity(2318UL, includeFoodProduced: true);
            legacyView.Settlements.Add(legacyCity);
            string labelLegacy = EnginePanelInspector.FormatFoodGrowthBreakdownLabel(legacyView, legacyCity);
            Check(!labelLegacy.Contains("property_breakdown:", StringComparison.Ordinal),
                $"Must omit property_breakdown pointer on pre-0.6.19 bridge: {labelLegacy}");
        });

        run("R301 CivicsShakedown osmosis preview compares enacted viewer choice against incoming choice", () =>
        {
            var view = BuildBaseView();
            view.CultureAndCivics.Civics.Add(new CivicStateDto
            {
                DefinitionName = "Civics_Leadership02",
                LocalizedName = "Administrative Law",
                Status = "Enacted",
                ActiveChoiceName = "Civics_Leadership02_Choice02",
                LocalizedActiveChoiceName = "Codified Laws",
                Choices = new List<CivicChoiceDto>
                {
                    new()
                    {
                        ChoiceIndex = 0,
                        Name = "Civics_Leadership02_Choice01",
                        LocalizedName = "Customary Law",
                        IdeologicalShift = "Social -3",
                        EffectLines = new List<string> { "Customary effect" },
                        CostModifierLines = new List<string> { "-50% Create Outpost cost" }
                    },
                    new()
                    {
                        ChoiceIndex = 1,
                        Name = "Civics_Leadership02_Choice02",
                        LocalizedName = "Codified Laws",
                        IdeologicalShift = "Social +3",
                        EffectLines = new List<string> { "Codified effect" },
                        CostModifierLines = new List<string> { "-50% Attach Outpost cost", "-25% Absorb City cost" }
                    }
                }
            });

            var resp = new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.CulturalOsmosisKind },
                Succeeded = true,
                SandboxFrame = 120,
                CulturalOsmosis = new CulturalOsmosisPreviewDto
                {
                    EventType = "CivicsShakedown",
                    CivicName = "Civics_Leadership02",
                    ChoiceName = "Civics_Leadership02_Choice01",
                    CurrentChoiceIndex = 1,
                    ForcedChoiceIndex = 0,
                    ChoiceCostModifierLines = new List<string> { "-50% Create Outpost cost" }
                }
            };

            string text = NativeEmpirePreviewPanels.Format(view, resp);
            Check(text.Contains("Current Enacted Choice (Replaced on Accept)", StringComparison.Ordinal) &&
                  text.Contains("`Civics_Leadership02_Choice02`", StringComparison.Ordinal) &&
                  text.Contains("IdeologicalShift=`Social +3`", StringComparison.Ordinal) &&
                  text.Contains("CurrentChoiceCostModifierLines", StringComparison.Ordinal) &&
                  text.Contains("-50% Attach Outpost cost", StringComparison.Ordinal) &&
                  text.Contains("ForcedChoiceIdeologicalShift", StringComparison.Ordinal) &&
                  text.Contains("`Social -3`", StringComparison.Ordinal),
                $"Osmosis civic preview must show current enacted vs incoming choice comparison:\n{text}");
        });

        run("R301 CivicsShakedown osmosis preview stays fail-closed when civic is absent or unenacted", () =>
        {
            var view = BuildBaseView();
            view.CultureAndCivics.Civics.Add(new CivicStateDto
            {
                DefinitionName = "Civics_Leadership02",
                Status = "Available"
            });

            var resp = new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.CulturalOsmosisKind },
                Succeeded = true,
                SandboxFrame = 120,
                CulturalOsmosis = new CulturalOsmosisPreviewDto
                {
                    EventType = "CivicsShakedown",
                    CivicName = "Civics_Leadership02",
                    ChoiceName = "Civics_Leadership02_Choice01",
                    CurrentChoiceIndex = -1,
                    ForcedChoiceIndex = 0
                }
            };

            string text = NativeEmpirePreviewPanels.Format(view, resp);
            Check(!text.Contains("Replaced on Accept", StringComparison.Ordinal) &&
                  text.Contains("Current Viewer Civic Status", StringComparison.Ordinal) &&
                  text.Contains("`Available`", StringComparison.Ordinal),
                $"Unenacted civic must not claim replacement:\n{text}");

            var emptyView = BuildBaseView();
            string emptyText = NativeEmpirePreviewPanels.Format(emptyView, resp);
            Check(!emptyText.Contains("Current Enacted Choice", StringComparison.Ordinal) &&
                  !emptyText.Contains("Current Viewer Civic Status", StringComparison.Ordinal),
                $"Missing civic must stay silent and fail-closed:\n{emptyText}");
        });

        run("R301 OsmosisEffects status DefinitionNotFound redirects to viewer osmosis preview without leaking foreign events", () =>
        {
            var view = BuildBaseView();
            view.CultureAndCivics.ActiveOsmosisEvents.Add(new CulturalOsmosisDto
            {
                PlayerEventId = "osmosis:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                Receiver = 1,
                InfluencerEmpireIndex = -1,
                IsChoice = true,
                OsmosisType = "CivicsShakedown",
                EffectsDefinition = "OsmosisEffectsCivicsShakedown"
            });

            var missOwn = new DefinitionInspectionDto
            {
                Succeeded = false,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeStatus,
                DefinitionName = "OsmosisEffectsCivicsShakedown",
                FailureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound,
                Message = "No StatusDefinition matched."
            };
            var (codeOwn, textOwn) = DefinitionInspectFormatter.FormatFailure(missOwn, view);
            Check(codeOwn == "DefinitionNotFound" &&
                  textOwn.Contains("Cultural Osmosis event rule identifier", StringComparison.Ordinal) &&
                  textOwn.Contains("targetId=\"osmosis:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\"", StringComparison.Ordinal),
                $"Own OsmosisEffects miss must redirect to viewer osmosis preview:\n{textOwn}");

            var foreignView = BuildBaseView();
            foreignView.CultureAndCivics.ActiveOsmosisEvents.Add(new CulturalOsmosisDto
            {
                PlayerEventId = "osmosis:ffffffffffffffffffffffffffffffff",
                Receiver = 2,
                InfluencerEmpireIndex = -1,
                IsChoice = true,
                OsmosisType = "CivicsShakedown",
                EffectsDefinition = "OsmosisEffectsOtherSeat"
            });
            var missForeign = new DefinitionInspectionDto
            {
                Succeeded = false,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeStatus,
                DefinitionName = "OsmosisEffectsOtherSeat",
                FailureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound,
                Message = "No StatusDefinition matched."
            };
            var (codeForeign, textForeign) = DefinitionInspectFormatter.FormatFailure(missForeign, foreignView);
            Check(codeForeign == "DefinitionNotFound" &&
                  !textForeign.Contains("ffffffffffffffffffffffffffffffff", StringComparison.Ordinal) &&
                  textForeign.Contains("osmosis:<eventId>", StringComparison.Ordinal),
                $"Foreign seat osmosis ID must never leak:\n{textForeign}");

            var plainMiss = new DefinitionInspectionDto
            {
                Succeeded = false,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeStatus,
                DefinitionName = "Status_NonExistent_XYZ",
                FailureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound,
                Message = "No StatusDefinition matched."
            };
            var (plainCode, plainText) = DefinitionInspectFormatter.FormatFailure(plainMiss, view);
            Check(plainCode == "DefinitionNotFound" &&
                  !plainText.Contains("Cultural Osmosis event rule identifier", StringComparison.Ordinal),
                $"Unrelated status miss must keep standard status guidance:\n{plainText}");
        });

        run("R301 civic panel and civic definition inspect cross-link unlocked city admin action status from viewer cities", () =>
        {
            var view = BuildBaseView();
            view.Settlements.Add(BuildCity(2318UL));
            view.CultureAndCivics.Civics.Add(new CivicStateDto
            {
                DefinitionName = "Civics_Religion01",
                LocalizedName = "Religious Tolerance",
                Status = "Enacted",
                ActiveChoiceName = "Civics_Religion01_Choice01",
                LocalizedActiveChoiceName = "Secularism Choice",
                Choices = new List<CivicChoiceDto>
                {
                    new()
                    {
                        ChoiceIndex = 0,
                        Name = "Civics_Religion01_Choice01",
                        LocalizedName = "Procession Choice",
                        EffectLines = new List<string> { "Unlocks action Procession" }
                    }
                }
            });
            view.CultureAndCivics.Civics.Add(new CivicStateDto
            {
                DefinitionName = "Civics_Religion03",
                LocalizedName = "Religious Rites",
                Status = "Available",
                CanEnactNow = true,
                Choices = new List<CivicChoiceDto>
                {
                    new()
                    {
                        ChoiceIndex = 0,
                        Name = "Civics_Religion03_Choice01",
                        LocalizedName = "Inquisition Choice",
                        EffectLines = new List<string> { "Unlocks action Inquisition" }
                    }
                }
            });

            string civicsDetail = EnginePanelInspector.InspectPanel(view, "civics", "Civics_Religion01");
            Check(civicsDetail.Contains("city_admin(op=\"procession\")", StringComparison.Ordinal) &&
                  civicsDetail.Contains("Status_Settlement_Procession", StringComparison.Ordinal) &&
                  civicsDetail.Contains("(2t)", StringComparison.Ordinal),
                $"Civics detail panel must show unlocked Procession status and duration:\n{civicsDetail}");

            string civicsLocked = EnginePanelInspector.InspectPanel(view, "civics", "Civics_Religion03");
            Check(civicsLocked.Contains("city_admin(op=\"inquisition\")", StringComparison.Ordinal) &&
                  civicsLocked.Contains("Status_Settlement_Inquisition", StringComparison.Ordinal) &&
                  civicsLocked.Contains("(1t)", StringComparison.Ordinal),
                $"Available locked civic choice must still show unlocked Inquisition status from own city UnlockSource:\n{civicsLocked}");

            var inspectDto = new DefinitionInspectionDto
            {
                Succeeded = true,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeCivic,
                DefinitionName = "Civics_Religion01",
                ChoiceName = "Civics_Religion01_Choice01",
                ViewerEmpireIndex = 1,
                Turn = 62,
                Source = "LiveDatabase"
            };
            string inspectText = DefinitionInspectFormatter.FormatResult(inspectDto, view);
            Check(inspectText.Contains("Own City Unlocked Action(s):", StringComparison.Ordinal) &&
                  inspectText.Contains("Status_Settlement_Procession", StringComparison.Ordinal) &&
                  inspectText.Contains("inspect_definition(definitionType=\"status\", definitionName=\"Status_Settlement_Procession\")", StringComparison.Ordinal),
                $"inspect_definition(civic) must cross-link viewer's unlocked city action status:\n{inspectText}");

            var noCityView = BuildBaseView();
            string noCityInspect = DefinitionInspectFormatter.FormatResult(inspectDto, noCityView);
            Check(!noCityInspect.Contains("Own City Unlocked Action(s):", StringComparison.Ordinal),
                $"Must emit nothing when viewer has no matching city action UnlockSource:\n{noCityInspect}");
        });
    }
}
