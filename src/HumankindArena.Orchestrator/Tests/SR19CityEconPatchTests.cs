using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-19 City &amp; Economy patch verification suite:
/// - SR19-CEP-1: CurrentRulesPanel.FormatInlineLiveAtmosphereTag renders -1 as None (below L0) / trimmed name,
///   never Atmosphere=L-1, while preserving 0 as L0 and null as omitted.
/// - SR19-CEP-2: CityQueueHandler rejects positionable ConstructibleAction (RazeDistrict) with
///   ActionSiteEvaluationRequired redirecting to map_city CityActionSites.
/// - SR19-CEP-3: LiveMapDatabase.MissingCatalogFacts adds strictly factual view-resident context to NoCatalogMatch
///   (built, queued, infra, other own city, own deposit mismatch, unlock tech) without aliases or Map45 leaks.
/// - SR19-CEP-4: FormatBeingStolenAlert surfaces tile= and dist= while keeping masked stealers hidden.
/// - SR19-CEP-5: FormatNeolithicOwnTribeFoodSummary appends [max army size] only when stock=0 and unitCount >= max,
///   and BuyoutLedger.PurchaseStatus appends stability-lock gloss for IncorrectSettlementStabilityState.
/// - SR19-CEP-6: Manual Era 1+ nomadic UnitCost=4 notes (preserving PatrolTests_128_Plus phrase) and EOL/BOM hygiene.
/// </summary>
public static class SR19CityEconPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR19-CEP-1: CurrentRulesPanel inline atmosphere tag renders -1 honestly (never L-1), keeps 0 distinct from null", () =>
        {
            EmpireCompleteHumanView MakeRulesView(int? level, string? levelName = null, string? statusName = null)
            {
                var v = BaseView(0, 356, 100);
                v.Economy.PollutionEnabled = false;
                v.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
                {
                    ViewerEmpireIndex = 0,
                    Turn = 356,
                    SandboxFrame = 100,
                    ClimateAndTimeline = new ClimateAndTimelineDto
                    {
                        IsPollutionDisabled = true,
                        HasWorldPollutionStarted = true,
                        AtmospherePollutionLevel = level,
                        AtmospherePollutionLevelName = levelName,
                        AtmospherePollutionStatusName = statusName,
                        WorldAtmospherePollutionStockExact = 0m
                    }
                };
                return v;
            }

            string negBlank = CurrentRulesPanel.Format(MakeRulesView(-1));
            Assert(negBlank.Contains("Atmosphere=None (below L0) (Status=None,", StringComparison.Ordinal) &&
                   !negBlank.Contains("L-1", StringComparison.Ordinal),
                $"AtmospherePollutionLevel=-1 with blank names must render None (below L0), never L-1. Got:\n{negBlank}");

            string negNamed = CurrentRulesPanel.Format(MakeRulesView(-1, "Pristine Air", "Clean"));
            Assert(negNamed.Contains("Atmosphere=Pristine Air (Status=Clean,", StringComparison.Ordinal) &&
                   !negNamed.Contains("L-1", StringComparison.Ordinal),
                $"AtmospherePollutionLevel=-1 with custom name must use trimmed name, never L-1. Got:\n{negNamed}");

            string zero = CurrentRulesPanel.Format(MakeRulesView(0, "Low", "Polluted"));
            Assert(zero.Contains("Atmosphere=L0 Low (Status=Polluted,", StringComparison.Ordinal),
                $"AtmospherePollutionLevel=0 must remain L0 Low. Got:\n{zero}");

            string missing = CurrentRulesPanel.Format(MakeRulesView(null));
            Assert(!missing.Contains("Atmosphere=", StringComparison.Ordinal),
                $"AtmospherePollutionLevel=null must omit Atmosphere= tag. Got:\n{missing}");
        });

        run("SR19-CEP-2: CityQueueHandler redirects ConstructibleAction_RazeDistrict to ActionSiteEvaluationRequired", () =>
        {
            var v = BaseView(2, 255, 500);
            var city = OwnCity(v, 7313UL, 10, 20);
            city.AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "ConstructibleAction_RazeDistrict",
                LocalizedName = "Raze District",
                Category = "ConstructibleAction",
                IsAvailable = true,
                IsPositionable = true,
                IsEmpireWideConstruction = false,
                IsSharedParticipation = false,
                IsArtificialWonder = false,
                AllowsBoroughExtension = null,
                ProviderEmpireIndex = -1
            });
            city.AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Food",
                LocalizedName = "Farmers Quarter",
                Category = "ExtensionDistrict",
                IsAvailable = true,
                IsPositionable = true,
                IsEmpireWideConstruction = false,
                IsSharedParticipation = false,
                IsArtificialWonder = false,
                AllowsBoroughExtension = true,
                ProviderEmpireIndex = -1
            });

            string? caughtCode = null;
            string? caughtMsg = null;
            try
            {
                EditableQueueToolHandler.MakeQueuePlan(v, "q1", new Dictionary<string, string>
                {
                    ["op"] = "top",
                    ["cityId"] = "7313",
                    ["item"] = "ConstructibleAction_RazeDistrict",
                    ["x"] = "1",
                    ["y"] = "1"
                }, research: false);
            }
            catch (EditableQueueToolHandler.QueueInputException ex)
            {
                caughtCode = ex.Code;
                caughtMsg = ex.Message;
            }
            Assert(caughtCode == "ActionSiteEvaluationRequired" &&
                   caughtMsg != null &&
                   caughtMsg.Contains("CityActionSites", StringComparison.Ordinal) &&
                   caughtMsg.Contains("map_city(cityId=\"7313\", previewItem=\"ConstructibleAction_RazeDistrict\")", StringComparison.Ordinal),
                $"Expected ActionSiteEvaluationRequired redirect for RazeDistrict, got code={caughtCode} msg={caughtMsg}");

            var normalPlan = EditableQueueToolHandler.MakeQueuePlan(v, "q2", new Dictionary<string, string>
            {
                ["op"] = "add",
                ["cityId"] = "7313",
                ["item"] = "Extension_Base_Food",
                ["x"] = "1",
                ["y"] = "1"
            }, research: false);
            Assert(normalPlan.Orders.Count == 1 && normalPlan.Orders[0].ActionType == "enqueue_construction",
                "Normal district enqueue must remain unaffected by ConstructibleAction redirect.");
        });

        run("SR19-CEP-3: MissingCatalogFacts reports factual context for built/queued/other/deposit/tech without aliases or leaks", () =>
        {
            var v = BaseView(0, 255, 600);
            var city = OwnCity(v, 7267UL, 10, 20);
            var other = OwnCity(v, 6350UL, 11, 30);
            city.Districts.Add(new DistrictCompleteState { DefinitionName = "Extension_Base_Research", TileIndex = 20 });
            city.BuiltInfrastructures.Add(new BuiltInfrastructureDto { DefinitionName = "Extension_Base_Research" });
            city.ConstructionQueue.Add(new QueuedConstructionDto { QueueIndex = 0, ConstructionId = 99UL, DefinitionName = "Extension_Base_Research", TargetTileIndex = 22 });
            city.ObservedConstructionQueueLength = 1;
            other.AvailableConstructions.Add(new AvailableConstructionDto { DefinitionName = "Extension_Base_Research", IsAvailable = true });
            city.DepositDevelopmentOptions.Add(new DepositDevelopmentOptionDto
            {
                TerritoryIndex = 10,
                ResourceName = "Resource31",
                ExtractorDefinitionName = "Extension_Base_Strategic01",
                CatalogMatchCount = 1,
                SimulationCatalogMatchCount = 1
            });
            v.Technology.AllTechnologies.Add(new TechnologyNodeDto
            {
                DefinitionName = "Technology_Era3_Science",
                State = "Available",
                UnlockedConstructibles = new List<string> { "Extension_Base_Research" }
            });

            string facts = LiveMapDatabase.MissingCatalogFacts(v, city, "Extension_Base_Research");
            Assert(facts.StartsWith("\nFactual catalog context: ", StringComparison.Ordinal) &&
                   facts.Contains("Built here: 1 district(s)", StringComparison.Ordinal) &&
                   facts.Contains("Already in built infrastructures", StringComparison.Ordinal) &&
                   facts.Contains("Queued here: 1 row(s)", StringComparison.Ordinal) &&
                   facts.Contains("In 1 other own city catalog(s)", StringComparison.Ordinal) &&
                   !facts.Contains("Did you mean", StringComparison.Ordinal) &&
                   !facts.Contains("DefinitionChanged", StringComparison.Ordinal) &&
                   !facts.Contains("Refresh the city", StringComparison.Ordinal) &&
                   !facts.Contains("ExtractionUnlocked", StringComparison.Ordinal) &&
                   !facts.Contains("snapshot=", StringComparison.Ordinal),
                $"Unexpected MissingCatalogFacts for Extension_Base_Research: {facts}");

            string depFacts = LiveMapDatabase.MissingCatalogFacts(v, city, "Resource31");
            Assert(depFacts.Contains("resource=Resource31", StringComparison.Ordinal) &&
                   depFacts.Contains("extractor=Extension_Base_Strategic01", StringComparison.Ordinal) &&
                   depFacts.Contains("CatalogMatchCount=1, SimMatchCount=1", StringComparison.Ordinal) &&
                   !depFacts.Contains("ExtractionUnlocked", StringComparison.Ordinal) &&
                   !depFacts.Contains("snapshot=", StringComparison.Ordinal),
                $"Unexpected MissingCatalogFacts for deposit resource mismatch: {depFacts}");

            string techFacts = LiveMapDatabase.MissingCatalogFacts(v, city, "Extension_Base_Research");
            Assert(techFacts.Contains("Unlock tech=Technology_Era3_Science (State=Available)", StringComparison.Ordinal),
                $"MissingCatalogFacts tech check failed: {techFacts}");
            Assert(LiveMapDatabase.MissingCatalogFacts(v, city, "Unknown_X").Length == 0,
                "Unknown item with no view-resident matches must return empty MissingCatalogFacts.");

            // Guard: unavailable sections or non-producing city must return empty.
            city.IsAbleToProduce = false;
            Assert(LiveMapDatabase.MissingCatalogFacts(v, city, "Extension_Base_Research") == string.Empty,
                "Non-producing city must not emit MissingCatalogFacts.");
            city.IsAbleToProduce = true;
            v.UnavailableSections.Add("Domain4.Settlements");
            Assert(LiveMapDatabase.MissingCatalogFacts(v, city, "Extension_Base_Research") == string.Empty,
                "UnavailableSections must suppress MissingCatalogFacts.");
        });

        run("SR19-CEP-4: FormatBeingStolenAlert surfaces tile= and dist= while keeping masked stealer hidden", () =>
        {
            var visibleSteal = new SettlementCompleteState
            {
                SettlementGuid = 1234UL, Status = "City", IsActivelyBeingStolen = true,
                ActiveTerritorySteals = new List<ActiveTerritoryStealDto>
                {
                    new()
                    {
                        TerritoryIndex = 12, TileIndex = 456, DistrictGuid = 789UL,
                        StealingArmyGuid = 555UL, StealerEmpireIndex = 2,
                        TurnAtStart = 145, TotalTurns = 5, ObservedTurn = 147
                    }
                }
            };
            string visibleText = EnginePanelInspector.FormatBeingStolenAlert(visibleSteal, expectedTurn: 147);
            Assert(visibleText.Contains("Terr#12", StringComparison.Ordinal) &&
                   visibleText.Contains("tile=456", StringComparison.Ordinal) &&
                   visibleText.Contains("dist=789", StringComparison.Ordinal) &&
                   visibleText.Contains("by E2", StringComparison.Ordinal) &&
                   visibleText.Contains("armyId=555", StringComparison.Ordinal),
                $"Visible steal alert missing tile/dist metadata: {visibleText}");

            var maskedSteal = new SettlementCompleteState
            {
                SettlementGuid = 1234UL, Status = "City", IsActivelyBeingStolen = true,
                ActiveTerritorySteals = new List<ActiveTerritoryStealDto>
                {
                    new()
                    {
                        TerritoryIndex = 12, TileIndex = 456, DistrictGuid = 789UL,
                        StealingArmyGuid = null, StealerEmpireIndex = null,
                        TurnAtStart = 145, TotalTurns = 5, ObservedTurn = 147
                    }
                }
            };
            string maskedText = EnginePanelInspector.FormatBeingStolenAlert(maskedSteal, expectedTurn: 147);
            Assert(maskedText.Contains("Terr#12", StringComparison.Ordinal) &&
                   maskedText.Contains("tile=456", StringComparison.Ordinal) &&
                   maskedText.Contains("dist=789", StringComparison.Ordinal) &&
                   !Regex.IsMatch(maskedText, @"\bby E\d+\b", RegexOptions.CultureInvariant) &&
                   !maskedText.Contains("armyId=", StringComparison.Ordinal),
                $"Masked steal alert leaked stealer identity: {maskedText}");
        });

        run("SR19-CEP-5: Neolithic [max army size] tag and BuyoutLedger IncorrectSettlementStabilityState gloss", () =>
        {
            var v = BaseView(0, 2, 20);
            v.EraAndCulture.CurrentEraIndex = 0;
            v.Military.ArmyMaximumSize = 4f;
            v.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 901UL, IsNomadic = true, NomadicGrowthStock = 0f, NomadicGrowthLimit = 20f, UnitsTotalCount = 4
            });
            v.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 902UL, IsNomadic = true, NomadicGrowthStock = 0f, NomadicGrowthLimit = 20f, UnitsTotalCount = 2
            });
            string econ = EnginePanelInspector.InspectPanel(v, "economy", null);
            Assert(econ.Contains("Army `901`: `TribeFood=0/20` [max army size]", StringComparison.Ordinal) &&
                   econ.Contains("Army `902`: `TribeFood=0/20`", StringComparison.Ordinal) &&
                   !econ.Contains("Army `902`: `TribeFood=0/20` [max army size]", StringComparison.Ordinal),
                $"TribeFood [max army size] tag mismatch:\n{econ}");

            var frozen = new QueuedConstructionDto
            {
                QueueIndex = 0,
                FailureFlags = "IncorrectSettlementStabilityState",
                Presentation = new QueuePresentationDto { Frozen = true, FailureFlags = "IncorrectSettlementStabilityState" }
            };
            string status = BuyoutLedger.PurchaseStatus(frozen);
            Assert(status.Contains("Buyout blocked.", StringComparison.Ordinal) &&
                   status.Contains("QueueFlags=IncorrectSettlementStabilityState", StringComparison.Ordinal) &&
                   status.Contains("UIFlags=IncorrectSettlementStabilityState", StringComparison.Ordinal) &&
                   status.Contains("PublicOrder/stability infrastructures may remain unblocked", StringComparison.Ordinal),
                $"BuyoutLedger stability-lock gloss missing: {status}");

            var otherFlag = new QueuedConstructionDto
            {
                QueueIndex = 0,
                FailureFlags = "SettlementBesieged",
                Presentation = new QueuePresentationDto { Frozen = true, FailureFlags = "SettlementBesieged" }
            };
            Assert(!BuyoutLedger.PurchaseStatus(otherFlag).Contains("stability lock", StringComparison.Ordinal),
                "Unrelated failure flags must not emit stability-lock gloss.");
        });

        run("SR19-CEP-6: Manuals use dynamic ArmySettleCampInstantUnitCost (no hardcoded 4 or dead SettleInfluenceCost) and files satisfy EOL/BOM hygiene", () =>
        {
            string root = FindRepoRoot();
            string m1 = File.ReadAllText(Path.Combine(root, "manuals", "01_neolithic_and_era_evolution.md"));
            string m2 = File.ReadAllText(Path.Combine(root, "manuals", "02_settlements_districts_and_economy.md"));
            Assert(m1.Contains("does **not** consume the founding Tribe/Army unit", StringComparison.Ordinal) &&
                   !m1.Contains("UnitCost=4", StringComparison.Ordinal) &&
                   m1.Contains("ArmySettleCampInstantUnitCost", StringComparison.Ordinal) &&
                   m1.Contains("NotEnoughUnits", StringComparison.Ordinal),
                "manuals/01 must keep Era-0 wording and use dynamic ArmySettleCampInstantUnitCost (no hardcoded UnitCost=4).");
            Assert(!m2.Contains("UnitCost=4", StringComparison.Ordinal) &&
                   !m2.Contains("SettleInfluenceCost", StringComparison.Ordinal) &&
                   m2.Contains("scales dynamically with your current owned territories/Cities", StringComparison.Ordinal) &&
                   m2.Contains("ArmySettleCampInstantUnitCost", StringComparison.Ordinal) &&
                   m2.Contains("NotEnoughUnits", StringComparison.Ordinal),
                "manuals/02 must drop dead SettleInfluenceCost / hardcoded UnitCost=4 while keeping dynamic scaling note.");

            string[] lfFiles =
            {
                "src/HumankindArena.CliHost/Panels/CurrentRulesPanel.cs",
                "src/HumankindArena.CliHost/Map/MapCityLens.CatalogReason.cs",
                "src/HumankindArena.CliHost/Map/MapCityLens.cs",
                "src/HumankindArena.CliHost/Map/SelectedDepositReadout.cs",
                "src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.PlacementRefresh.cs",
                "src/HumankindArena.Orchestrator/Tools/LiveFormationPanel.cs",
                "src/HumankindArena.CliHost/Panels/SettlementDynamics.cs",
                "src/HumankindArena.CliHost/Panels/BuyoutLedger.cs",
                "manuals/01_neolithic_and_era_evolution.md",
                "manuals/02_settlements_districts_and_economy.md",
                "src/HumankindArena.Orchestrator/Tests/SR19CityEconPatchTests.cs"
            };
            foreach (string rel in lfFiles)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"Unexpected UTF-8 BOM in {rel}");
                Assert(!bytes.Contains((byte)'\r'), $"Unexpected CR byte in LF file {rel}");
            }
            string[] crlfFiles =
            {
                "src/HumankindArena.Orchestrator/Tools/Queues/CityQueueHandler.cs",
                "src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs"
            };
            foreach (string rel in crlfFiles)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"Unexpected UTF-8 BOM in {rel}");
                Assert(bytes.Contains((byte)'\r'), $"Expected CRLF preserved in {rel}");
            }
        });

        run("SR19-CEP-7 (SR20 D07/D08): LiveFormationPanel 10-case dynamic cost matrix (zero hardcoded UnitCost=4 or dead SettleInfluenceCost)", () =>
        {
            List<EngineFlags> Flags(string? name) => new()
            {
                new() { EnumType = "ArmyActionFailureFlags_Part1", MaskHex = name == null ? "0x0" : "0x100000000000000", Names = name == null ? Array.Empty<string>() : new[] { name } },
                new() { EnumType = "ArmyActionFailureFlags_Part2", MaskHex = "0x0", Names = Array.Empty<string>() }
            };
            (string reason, int era, decimal? general, float? map, bool nomad)[] cases =
            {
                ("NotEnoughUnits", 0, 6m, null, true),
                ("NotEnoughUnits", 1, 6m, null, true),
                ("NotEnoughUnits", 2, 2m, null, true),
                ("NotEnoughUnits", 2, null, null, true),
                ("NotEnoughUnits", 2, 4m, null, true),
                ("NotEnoughUnits", 2, 6m, null, false),
                ("NotEnoughInfluence", 1, 20m, 15f, true),
                ("NotEnoughInfluence", 1, 20m, null, true),
                ("NotEnoughInfluence", 1, null, 15f, true),
                ("NotEnoughInfluence", 1, null, null, true)
            };
            foreach (var c in cases)
            {
                var v = BaseView(3, 3, 200);
                v.EraAndCulture.CurrentEraIndex = c.era;
                v.Economy.InfluenceStock = 8f;
                v.Economy.InfluenceStockExact = 8m;
                v.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 7, OwnerEmpireIndex = -1, SettleInfluenceCost = c.map });
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 11, Column = 1, Row = 1, TerritoryIndex = 7, VisibilityState = "LiveVisible" });
                v.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 724UL, OwnerEmpireIndex = 3, TileIndex = 11, Column = 1, Row = 1, TerritoryIndex = 7,
                    IsNomadic = c.nomad, UnitsTotalCount = 1, Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL } }
                });
                var q = FormationRoster.Select(v, false, 724UL)!;
                bool isUnits = c.reason == "NotEnoughUnits";
                var menu = new FormationMenu
                {
                    Selection = q, Frame = q.FromFrame,
                    CurrentSettlementSite = new CurrentSettlementSiteDto { Tile = q.Tile, Frame = q.FromFrame, CreateCamp = Flags(c.reason), FoundCity = Flags(null) },
                    Buttons = new List<FormationButton>
                    {
                        new()
                        {
                            Name = "CreateCamp", Ready = false, FailureFlags = Flags(c.reason), OwnRestrictions = new[] { c.reason },
                            UnitCostExact = isUnits ? c.general : null, InfluenceExact = isUnits ? null : c.general
                        }
                    }
                };
                var res = LiveFormationPanel.ReadAsync(v, 3, 3, "actions:army:724", null,
                    (_, _) => System.Threading.Tasks.Task.FromResult<FormationMenu?>(menu), default).GetAwaiter().GetResult();
                Assert(res.Succeeded &&
                       res.Feedback.Contains("Camp site quote unavailable.", StringComparison.Ordinal) &&
                       !res.Feedback.Contains("require UnitCost=4", StringComparison.Ordinal) &&
                       !res.Feedback.Contains("map SettleInfluenceCost", StringComparison.Ordinal) &&
                       !res.Feedback.Contains("est. shortfall=", StringComparison.Ordinal),
                    $"Case {c} leaked hardcoded 4 or dead SettleInfluenceCost:\n{res.Feedback}");
                if (isUnits)
                {
                    Assert(res.Feedback.Contains("army units=1", StringComparison.Ordinal), $"Case {c} missing army units=1:\n{res.Feedback}");
                    if (c.general is decimal u)
                        Assert(res.Feedback.Contains($"general button UnitCost={u:G29}", StringComparison.Ordinal) &&
                               res.Feedback.Contains($"shortfall={u - 1m:G29}", StringComparison.Ordinal),
                            $"Case {c} missing dynamic button UnitCost={u}:\n{res.Feedback}");
                    else
                        Assert(res.Feedback.Contains("UnitCost unavailable", StringComparison.Ordinal) &&
                               res.Feedback.Contains("ArmySettleCampInstantUnitCost", StringComparison.Ordinal),
                            $"Case {c} missing unavailable/rule-pointer guidance:\n{res.Feedback}");
                }
                else
                {
                    Assert(res.Feedback.Contains("InfluenceStock=8", StringComparison.Ordinal) &&
                           res.Feedback.Contains("site-specific quote unavailable", StringComparison.Ordinal),
                        $"Case {c} missing InfluenceStock/unavailable note:\n{res.Feedback}");
                    if (c.general is decimal inf)
                        Assert(res.Feedback.Contains($"general button Influence={inf:G29}", StringComparison.Ordinal) &&
                               res.Feedback.Contains($"shortfall={inf - 8m:G29}", StringComparison.Ordinal),
                            $"Case {c} missing button Influence={inf}:\n{res.Feedback}");
                    else
                        Assert(!res.Feedback.Contains("general button Influence=", StringComparison.Ordinal),
                            $"Case {c} fabricated button Influence:\n{res.Feedback}");
                }

                // HasCampButton guard remains intact: CampPrice != null with Ready=false must still fail closed.
                if (c.reason == "NotEnoughInfluence" && c.general == 20m && c.map == null)
                {
                    menu.CurrentSettlementSite.CampPrice = new CampPlacementPriceDto
                    {
                        GameId = q.GameId, LoadId = q.LoadId, Viewer = q.Viewer, Turn = q.Turn,
                        Frame = q.FromFrame, ArmyGuid = q.Formation, Tile = q.Tile, InstantInfluenceCostExact = 20m
                    };
                    var resRejected = LiveFormationPanel.ReadAsync(v, 3, 3, "actions:army:724", null,
                        (_, _) => System.Threading.Tasks.Task.FromResult<FormationMenu?>(menu), default).GetAwaiter().GetResult();
                    Assert(!resRejected.Succeeded, "Disabled CreateCamp button must still reject non-null CampPrice.");
                }
            }
        });

        run("SR19-CEP-8 (SR19-B FB#1): map_hex Camp deposit labels Money/Population SiteTotal as channel-denied for Status=Camp", () =>
        {
            var v = BaseView(2, 17, 300);
            v.Meta.WorldWidth = 10;
            v.Meta.WorldHeight = 10;
            v.Meta.WorldSeed = null;
            v.Economy.FixedPointScale = 1000;
            v.Economy.MoneyStock = 100f;
            v.Economy.MoneyStockExact = 100m;
            v.Economy.MoneyStockRaw = 100000;
            v.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Luxury01", MapResourceName = "Luxury01", HasAppeared = true, IsDiscovered = true });
            v.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 44, Column = 4, Row = 4, TerritoryIndex = 9, VisibilityState = "LiveVisible",
                ResourceDepositIndex = 12, ResourceDepositName = "Luxury01"
            });
            v.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 9, OwnerEmpireIndex = 2, SettlementGuid = 1550UL,
                ExploredResourceDeposits = new List<ResourceDepositDto>
                {
                    new()
                    {
                        TileIndex = 44, Column = 4, Row = 4, TerritoryIndex = 9, DepositIndex = 12,
                        ResourceName = "Luxury01", ExtractorStateKnown = true, HasExtractor = false, OwnerEmpireIndex = 2
                    }
                }
            });
            v.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1550UL, Status = "Camp", MainTerritoryIndex = 9,
                DepositDevelopmentOptions = new List<DepositDevelopmentOptionDto>
                {
                    new()
                    {
                        TileIndex = 44, Column = 4, Row = 4, TerritoryIndex = 9, DepositIndex = 12,
                        ResourceName = "Luxury01", ExtractorDefinitionName = "Extension_Base_Luxury",
                        AlreadyExtracted = false, CatalogMatchCount = 1, SimulationCatalogMatchCount = 1,
                        IsPlacementValid = true, CanBuyWithMoney = true, CanAffordMoney = true, MoneyTotalExact = 74m,
                        CanBuyWithInfluence = true, CanAffordInfluence = true, InfluenceTotalExact = 120m,
                        CanBuyWithPopulation = false, CanAffordPopulation = false, PopulationCost = 1f
                    }
                },
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "Extension_Base_Luxury", IsPositionable = true, ProviderEmpireIndex = -1,
                        BuyoutInputs = new CatalogBuyoutInputs
                        {
                            SettlementStatus = "Camp", Captured = false,
                            DefinitionAllowsBuyout = true, DefinitionAllowsPopulation = true,
                            BuyoutWithMoney = true, BuyoutWithInfluence = true, BuyoutWithPopulation = true,
                            MoneyOnly = false, InfluenceOnly = false
                        }
                    }
                }
            });
            string hex = LiveMapDatabase.ExecuteMapHex(v, 4, 4, null, null);
            Assert(hex.Contains("SiteTotal=74 [blocked: channel denied (Status=Camp)]", StringComparison.Ordinal) &&
                   hex.Contains("Population check=False affordable=False SiteBuyout=1 [blocked: channel denied (Status=Camp)]", StringComparison.Ordinal) &&
                   hex.Contains("Influence check=True affordable=True SiteTotal=120", StringComparison.Ordinal) &&
                   !hex.Contains("SiteTotal=120 [blocked:", StringComparison.Ordinal),
                $"Expected Camp channel-denied labels on Money/Population only. Got:\n{hex}");
        });
    }

    private static EmpireCompleteHumanView BaseView(int seat, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "sr19_cep",
            LoadId = "sr19_load",
            BridgeVersion = ArenaRelease.Current,
            EmpireIndex = seat,
            Turn = turn,
            SandboxFrame = frame,
            IsAlive = true,
            IsReady = false,
            NumberOfMajorEmpires = 4,
            WorldWidth = 10,
            WorldHeight = 10
        },
        Map = new MapVisionState { HexTilesIncluded = true }
    };

    private static SettlementCompleteState OwnCity(EmpireCompleteHumanView view, ulong guid, int territory, int tile)
    {
        var city = new SettlementCompleteState
        {
            SettlementGuid = guid,
            Name = $"City{guid}",
            Status = "City",
            IsAbleToProduce = true,
            MainTerritoryIndex = territory,
            TileIndex = tile,
            ObservedConstructionQueueLength = 0
        };
        view.Settlements.Add(city);
        view.Map.ExploredTerritories.Add(new TerritoryCompleteState
        {
            TerritoryIndex = territory,
            SettlementGuid = guid,
            OwnerEmpireIndex = view.Meta.EmpireIndex
        });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = tile,
            Column = tile % view.Meta.WorldWidth,
            Row = tile / view.Meta.WorldWidth,
            TerritoryIndex = territory,
            VisibilityState = "LiveVisible"
        });
        if (!view.Map.ExploredHexTiles.Any(h => h.TileIndex == 11))
        {
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 11,
                Column = 1,
                Row = 1,
                TerritoryIndex = territory,
                VisibilityState = "LiveVisible"
            });
        }
        return city;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "manuals")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root containing manuals/ and src/.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
