using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-18 City &amp; Economy patch verification suite:
/// - B06: per-city occ/vac/maxMov, Captured city Industry/Science block, non-aborting incomplete city,
///   executable spawnType@(x,y) combos, and city_workers availability gating.
/// - A06: SettlementOperations levy remaining-pop / unknown-cost readout &amp; Bridge null-def guard.
/// - Occupation / C06: Ransack/Siege recovery diagnostics, QueueInputs CityProductionLocked,
///   SummarizeDepositBlockReasons CapturedCity, review-path captured guard, DepositOrders call count = 2.
/// - InvestmentQuoteDto (SR16-A 20/20): empty-bullet fix, ready-first sorting, summary breakdown/topBlock.
/// - FB#5 &amp; #669 &amp; #668: policy prior-workplace snapshot, AffinityModeRemainingActiveDuration int?,
///   MapAndSettlementExtractor OnOwnTile guard, and pure-LF / CRLF / 0-BOM / line-cap hygiene.
/// </summary>
public static class SR18CityEconPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        R290ContextTests.Register(run);
        run("SR18-CEP-1 (B06): EnrichCityWorkers adds occ/vac/maxMov, blocks Captured Industry/Science, handles incomplete sibling, gates availability", () =>
        {
            var view = BaseView(0, 296, 18);
            view.Settlements.Add(CityWithJobs(903UL, "City903", "None", (9, 9), (19, 19), (14, 14), (18, 19)));
            view.Settlements.Add(CityWithJobs(1550UL, "City1550", "None", (10, 10), (29, 29), (17, 17), (17, 17)));
            view.Settlements.Add(CityWithJobs(1820UL, "Sidon", "Captured", (1, 2), (0, 3), (2, 3), (0, 3)));

            var p = CloneParameters("city_workers");
            DynamicActionSchemaPersonalizer.Enrich("city_workers", p, view);
            DynamicActionSchemaPersonalizer.Enrich("city_workers", p, view);

            string jobDesc = p["properties"]!["job"]!["description"]!.GetValue<string>();
            string toJobDesc = p["properties"]!["toJob"]!["description"]!.GetValue<string>();
            Assert(jobDesc.Contains("Global enum describes parameter type across cities; per-city valid moves:", StringComparison.Ordinal) &&
                   jobDesc.Contains("903(Food 9/9, Industry 19/19, Money 14/14, Science 18/19: food>science; industry>science; money>science)", StringComparison.Ordinal) &&
                   jobDesc.Contains("1550(Food 10/10, Industry 29/29, Money 17/17, Science 17/17: none)", StringComparison.Ordinal) &&
                   jobDesc.Contains("1820(Food 1/2, Industry 0/3, Money 2/3, Science 0/3: food>money; money>food)", StringComparison.Ordinal) &&
                   jobDesc.Contains("captured:toJob=food|money_only", StringComparison.Ordinal) &&
                   jobDesc.Contains("occ=60/61, vac=1, maxMov=1", StringComparison.Ordinal) &&
                   jobDesc.Split(" Live note:").Length == 2 && toJobDesc.Split(" Live note:").Length == 2 &&
                   toJobDesc.EndsWith("See job for transfers and limits by city.", StringComparison.Ordinal) &&
                   !toJobDesc.Contains("occ=") && !toJobDesc.Contains("903(") && !toJobDesc.Contains("1820("),
                   "A transfer limit or captured-city restriction was lost or duplicated.");

            // Incomplete sibling city keeps enums fail-open while still annotating healthy sibling.
            var mixedView = BaseView(0, 296, 18);
            mixedView.Settlements.Add(CityWithJobs(903UL, "Healthy", "None", (9, 9), (19, 19), (14, 14), (18, 19)));
            mixedView.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 999UL, Name = "Partial", Status = "City",
                Workplaces = new List<WorkplaceSlotDto>
                {
                    new() { WorkplaceType = "Food", AssignedPopulation = 1f, MaxSlots = 2f },
                    new() { WorkplaceType = "Industry", AssignedPopulation = 1f, MaxSlots = 2f },
                    new() { WorkplaceType = "Money", AssignedPopulation = 1f, MaxSlots = 2f }
                }
            });
            var mp = CloneParameters("city_workers");
            DynamicActionSchemaPersonalizer.Enrich("city_workers", mp, mixedView);
            Assert(ReadEnum(mp, "job").SequenceEqual(new[] { "food", "industry", "money", "science" }) &&
                   ReadEnum(mp, "toJob").SequenceEqual(new[] { "food", "industry", "money", "science" }) &&
                   mp["properties"]!["job"]!["description"]!.GetValue<string>().Contains("999(incomplete: unknown)", StringComparison.Ordinal) &&
                   mp["properties"]!["job"]!["description"]!.GetValue<string>().Contains("occ=60/61, vac=1, maxMov=1", StringComparison.Ordinal),
                "Mixed healthy + incomplete city must fail open enums while keeping per-city notes.");

            // ActionAvailabilityEvaluator: all full => unavailable; null slot => fail-open available.
            var fullView = BaseView(0, 296, 18);
            fullView.Settlements.Add(CityWithJobs(1550UL, "FullA", "None", (10, 10), (29, 29), (17, 17), (17, 17)));
            var fullAvail = ActionAvailabilityEvaluator.EvaluateToolAvailability("city_workers", fullView);
            Assert(!fullAvail.IsAvailable && fullAvail.Reason == "NoValidSameCityWorkerTransfer",
                $"All-full city must hide city_workers, got: {fullAvail}");

            fullView.Settlements[0].Workplaces[0].MaxSlots = null;
            var unknownAvail = ActionAvailabilityEvaluator.EvaluateToolAvailability("city_workers", fullView);
            Assert(unknownAvail.IsAvailable && unknownAvail.Reason == "HasWorkplaceSlots",
                $"Unknown slot must fail open city_workers, got: {unknownAvail}");
        });

        run("SR18-CEP-2 (B06): EnrichChangeUnitSpawnPosition emits global-enum disclaimer and executable (cityId, spawnType@x,y) combos", () =>
        {
            var view = BaseView(0, 296, 18);
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 818UL, Name = "Port", Status = "City",
                UnitSpawnSlots = new List<UnitSpawnSlotDto>
                {
                    new() { UnitSpawnType = UnitSpawnTypeNames.Land, CanSelectNow = true, IsSelected = true },
                    new() { UnitSpawnType = UnitSpawnTypeNames.Maritime, CanSelectNow = true, IsSelected = true }
                },
                AvailableSpawns = new List<AvailableSpawnDto>
                {
                    new() { UnitSpawnType = UnitSpawnTypeNames.Land, CanSelectNow = true, IsSelected = false, Column = 1, Row = 2 },
                    new() { UnitSpawnType = UnitSpawnTypeNames.Maritime, CanSelectNow = true, IsSelected = false, Column = 3, Row = 4 }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 903UL, Name = "Inland", Status = "City",
                UnitSpawnSlots = new List<UnitSpawnSlotDto>
                {
                    new() { UnitSpawnType = UnitSpawnTypeNames.Land, CanSelectNow = true, IsSelected = true }
                },
                AvailableSpawns = new List<AvailableSpawnDto>
                {
                    new() { UnitSpawnType = UnitSpawnTypeNames.Land, CanSelectNow = true, IsSelected = false, Column = 5, Row = 6 }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 999UL, Name = "NoAlt", Status = "City",
                UnitSpawnSlots = new List<UnitSpawnSlotDto> { new() { UnitSpawnType = UnitSpawnTypeNames.Land, CanSelectNow = true, IsSelected = true } },
                AvailableSpawns = new List<AvailableSpawnDto> { new() { UnitSpawnType = UnitSpawnTypeNames.Land, CanSelectNow = true, IsSelected = true, Column = 7, Row = 8 } }
            });

            var p = CloneParameters("change_unit_spawn_position");
            DynamicActionSchemaPersonalizer.Enrich("change_unit_spawn_position", p, view);
            DynamicActionSchemaPersonalizer.Enrich("change_unit_spawn_position", p, view);
            string spDesc = p["properties"]!["spawnType"]!["description"]!.GetValue<string>();
            string cDesc = p["properties"]!["cityId"]!["description"]!.GetValue<string>();
            Assert(spDesc.Contains("Global enum describes parameter type across cities only.", StringComparison.Ordinal) &&
                   spDesc.Contains("Ready spawn types with unselected alternatives: Land, Maritime.", StringComparison.Ordinal) &&
                   spDesc.EndsWith("See cityId for types and listed coordinates.", StringComparison.Ordinal) &&
                   !spDesc.Contains("[818:") && !spDesc.Contains("Executable (") &&
                   spDesc.Split(" Live note:").Length == 2 && cDesc.Split(" Live note:").Length == 2 &&
                   cDesc.Contains("Cities with ready alternative spawn pins: [818: Land, Maritime]; [903: Land].", StringComparison.Ordinal) &&
                   cDesc.Contains("Executable (cityId, spawnType@x,y): [818: Land@(1,2); Maritime@(3,4)]; [903: Land@(5,6)]; [999: none].", StringComparison.Ordinal),
                $"Unexpected spawn description:\nspawnType={spDesc}\ncityId={cDesc}");
        });

        run("SR18-CEP-3 (A06): SettlementOperations levy readout reports remaining population and unknown cost", () =>
        {
            var view = BaseView(0, 150, 20);
            view.EraAndCulture.AffinityOrientation = "Militarist";
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 501UL, Name = "Sparta", Status = "City", Population = 6f, IsAbleToProduce = true,
                RaiseReservistAction = new SettlementActionDto
                {
                    IsAvailable = true, FailureFlags = "None", PopulationCost = 2f, PopulationCostExact = 2m
                }
            });
            string okText = SettlementOperations.Read(view, view.Settlements, "actions");
            Assert(okText.Contains("one-shot levy", StringComparison.Ordinal) &&
                   okText.Contains("-> 4 remaining after levy", StringComparison.Ordinal),
                $"Expected remaining pop after levy:\n{okText}");

            view.Settlements[0].RaiseReservistAction.PopulationCost = null;
            view.Settlements[0].RaiseReservistAction.PopulationCostExact = null;
            string unkText = SettlementOperations.Read(view, view.Settlements, "actions");
            Assert(unkText.Contains("cost unknown", StringComparison.Ordinal) &&
                   unkText.Contains("Population levy cost unknown", StringComparison.Ordinal),
                $"Expected unknown levy cost warning:\n{unkText}");
        });

        run("SR18-CEP-4 (Occupation/C06): Recovery diagnostics, CityProductionLocked, CapturedCity block reason, review guard", () =>
        {
            var view = BaseView(2, 150, 577);
            view.Map = new MapVisionState
            {
                HexTilesIncluded = true, TotalWorldTiles = 1600,
                ExploredTerritories = new() { new() { TerritoryIndex = 3, OwnerEmpireIndex = 2, SettlementGuid = 1820UL } },
                ExploredHexTiles = new() { new() { TileIndex = 1, Column = 1, Row = 0, TerritoryIndex = 3, VisibilityState = "LiveVisible" } }
            };
            view.Military.ActiveRansacks.Add(new ActiveRansackDto
            {
                ArmyGuid = 77UL, ArmyEmpireIndex = 1, TileIndex = 1, Column = 1, Row = 0,
                InitialDuration = 3, RemainingTurns = 2
            });
            var opt = new DepositDevelopmentOptionDto
            {
                DepositIndex = 5, TileIndex = 1, Column = 1, Row = 0, TerritoryIndex = 3,
                ResourceName = "Copper", ExtractorDefinitionName = "Extension_Base_Strategic02",
                AlreadyExtracted = false, IsAvailable = true, IsPlacementValid = true,
                IsInSettlementCatalog = true, ExtractionUnlocked = true,
                CatalogMatchCount = 1, SimulationCatalogMatchCount = 1,
                CanBuyWithMoney = true, MoneyTotalExact = 81m, CanAffordMoney = true,
                CanBuyWithPopulation = true, PopulationCost = 1f, CanAffordPopulation = true,
                CanBuyWithInfluence = false, CanAffordInfluence = false
            };
            var sidon = new SettlementCompleteState
            {
                SettlementGuid = 1820UL, Name = "Sidon", Status = "City", CityFlags = "Captured",
                IsAbleToProduce = false, MainTerritoryIndex = 3, TileIndex = 0, Column = 0, Row = 0,
                Districts = new() { new() { TileIndex = 1, Column = 1, Row = 0, RansackHealthRatio = 0.5f, InactiveFlags = "Ransacked" } },
                ActiveStatuses = new() { new() { DefinitionName = "Status_City_RansackLock", LocalizedName = "Ransack Recovery", RemainingTurns = 2 } },
                AvailableConstructions = new(), // Intentionally empty to exercise missing-row review bypass fix!
                DepositDevelopmentOptions = new() { opt },
                ConstructionQueue = new() { new() { QueueIndex = 0, ConstructionId = 99UL, DefinitionName = "Extension_Base_Food" } }
            };
            view.Settlements.Add(sidon);

            string brief = OccupationReading.FormatProductionUnavailableBrief(view, sidon);
            Assert(brief.Contains("Ransack@(1,0) 2/3t", StringComparison.Ordinal) &&
                   brief.Contains("DamagedOrInactiveDistricts=1", StringComparison.Ordinal) &&
                   brief.Contains("Ransack Recovery (2t remaining)", StringComparison.Ordinal),
                $"Expected ransack recovery details:\n{brief}");

            string cityText = OccupationReading.City(view, sidon);
            Assert(cityText.Contains("recheck production after a change in occupation", StringComparison.Ordinal) &&
                   cityText.Contains("Production unavailable", StringComparison.Ordinal) &&
                   cityText.Contains("[Reference only]", StringComparison.Ordinal) &&
                   !cityText.Contains("resumes only when occupation ends", StringComparison.Ordinal) &&
                   cityText.Contains("city_queue add/top/start_shared/shared", StringComparison.Ordinal) &&
                   cityText.Contains("city_workers toJob=Food|Money", StringComparison.Ordinal),
                $"Expected observed lock and separate recovery guidance:\n{cityText}");

            string blockReasons = ActionAvailabilityEvaluator.SummarizeDepositBlockReasons(
                new[] { ((SettlementCompleteState?)sidon, opt) });
            Assert(blockReasons == "CapturedCity=1", $"Expected CapturedCity=1, got '{blockReasons}'.");

            bool blockedAdd = false;
            try
            {
                EditableQueueToolHandler.MakeQueuePlan(view, "q1",
                    new Dictionary<string, string> { ["cityId"] = "1820", ["op"] = "add", ["item"] = "Extension_Base_Food" },
                    research: false);
            }
            catch (EditableQueueToolHandler.QueueInputException ex)
            {
                blockedAdd = ex.Code == "CityProductionLocked";
            }
            Assert(blockedAdd, "city_queue add on non-producing captured city must throw CityProductionLocked.");

            var removePlan = EditableQueueToolHandler.MakeQueuePlan(view, "q2",
                new Dictionary<string, string> { ["cityId"] = "1820", ["op"] = "remove", ["index"] = "0" },
                research: false);
            Assert(removePlan.Orders.Count == 1, "city_queue remove must remain allowed on non-producing city.");

            var valMi = typeof(SimulationOrderToolHandler).GetMethod(
                "ValidateSettlementAndEconomy", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
            var cmd = new GameActionCommandDto
            {
                ActionId = "dep-rev-empty", ActionType = "buyout_available_construction",
                Parameters = new()
                {
                    ["settlementGuid"] = "1820", ["constructibleName"] = "Extension_Base_Strategic02",
                    ["tileIndex"] = "1", ["currency"] = "Money",
                    ["review"] = OutpostPurchase.Review(2, 150, 1820UL, opt, "Money")
                }
            };
            string? err = (string?)valMi.Invoke(null, new object[] { cmd, view, cmd.Parameters, cmd.ActionType, view.Meta.WorldWidth });
            Assert(err != null && err.Contains("DirectBuyoutChannelBlocked", StringComparison.Ordinal) &&
                   err.Contains("CityFlags.Captured", StringComparison.Ordinal),
                $"Captured review buyout with empty AvailableConstructions must be blocked, got: {err}");
        });

        run("SR18-CEP-5 (InvestmentPanel): Drops dangling empty bullets, sorts ready first, adds breakdown/topBlock & empty-list reason", () =>
        {
            var view = BaseView(1, 151, 100);
            view.Meta.NumberOfMajorEmpires = 4;
            view.EraAndCulture.AffinityOrientation = "Merchant";
            view.Economy.InfluenceStockExact = 50m;
            view.Economy.Resources.Add(new EmpireResourceStateDto { MapResourceName = "Resource29", Name = "Silk", HasAppeared = true });
            view.Map = new MapVisionState
            {
                HexTilesIncluded = true, TotalWorldTiles = 1600,
                ExploredTerritories = new()
                {
                    new()
                    {
                        TerritoryIndex = 1, OwnerEmpireIndex = 1,
                        ExploredResourceDeposits = new()
                        {
                            new() { TileIndex = 2, Column = 2, Row = 0, TerritoryIndex = 1, DepositIndex = 10, ResourceName = "Resource29", OwnerEmpireIndex = 1, ExtractorStateKnown = true, HasExtractor = true, IsRansacked = false },
                            new() { TileIndex = 3, Column = 3, Row = 0, TerritoryIndex = 1, DepositIndex = 11, ResourceName = "Resource29", OwnerEmpireIndex = 1, ExtractorStateKnown = true, HasExtractor = false, IsRansacked = false }
                        }
                    }
                }
            };
            view.EraAndCulture.PowerInvestor = new PowerInvestorDto
            {
                ViewerEmpireIndex = 1, Turn = 151, CompletedInvestments = 2, FailureFlags = "None",
                StockExact = 5m, ThresholdExact = 5m, InfluenceCostExact = 10m,
                Deposits = new()
                {
                    new() { ViewerEmpireIndex = 1, OwnerEmpireIndex = 1, TileIndex = 2, DepositIndex = 10, Resource = "Resource29", Outcome = "InvestInMyExtractor", FailureFlags = "ResourceNotDiscovered", AffinityFlags = "None", InfluenceCostExact = 10m },
                    new() { ViewerEmpireIndex = 1, OwnerEmpireIndex = 1, TileIndex = 3, DepositIndex = 11, Resource = "Resource29", Outcome = "BuildExtractorForMe", FailureFlags = "None", AffinityFlags = "None", InfluenceCostExact = 10m }
                }
            };
            string summary = InvestmentPanel.Summary(view);
            string rendered = InvestmentPanel.Render(view);
            Assert(summary.Contains("ready=1/2 [build=1, invest=0, minor=0]", StringComparison.Ordinal) &&
                   summary.Contains("topBlock=ResourceNotDiscovered(1)", StringComparison.Ordinal) &&
                   !rendered.Split('\n').Any(l => l.TrimEnd('\r') == "- "),
                $"Unexpected InvestmentPanel output:\n{summary}\n{rendered}");
            int readyIdx = rendered.IndexOf("x=3, y=0", StringComparison.Ordinal);
            int blockedIdx = rendered.IndexOf("(2,0)", StringComparison.Ordinal);
            Assert(readyIdx >= 0 && blockedIdx > readyIdx, "Ready investment quote must render before blocked quote.");

            view.EraAndCulture.PowerInvestor.Deposits.Clear();
            view.EraAndCulture.PowerInvestor.FailureFlags = "ActionNotReady";
            string emptyRender = InvestmentPanel.Render(view);
            Assert(emptyRender.Contains("No per-tile quotes evaluated while global FailureFlags=`ActionNotReady`", StringComparison.Ordinal),
                $"Empty blocked deposits must explain why:\n{emptyRender}");
        });

        run("SR18-CEP-6 (FB#5, #669, #668 & Hygiene): SettlementUiInputs int?, OnOwnTile, policy prior snapshot, EOL/BOM/call-count", () =>
        {
            Assert(typeof(SettlementUiInputsDto).GetProperty("AffinityModeRemainingActiveDuration")!.PropertyType == typeof(int?),
                "AffinityModeRemainingActiveDuration must be int?.");

            string root = FindRepoRoot();
            string mapExt = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs"));
            Assert(mapExt.Contains("NativeValue.FiniteTurns(ui.AffinityModeRemainingActiveDuration)", StringComparison.Ordinal) &&
                   mapExt.Contains("OnOwnTile(tile.Army.EmpireIndex, tile.Army.SimulationEntityGUID, t)", StringComparison.Ordinal) &&
                   mapExt.Contains("OnOwnTile(army.EmpireIndex, army.SimulationEntityGUID, army.TileIndex)", StringComparison.Ordinal) &&
                   mapExt.Contains("MapRaiseReservistAction(s.RaiseReservistActionInfos, me)", StringComparison.Ordinal),
                "MapAndSettlementExtractor missing SR-18 FiniteTurns/OnOwnTile/MapRaiseReservistAction guards.");

            string depOrders = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Orders/DepositOrders.cs"));
            Assert(Regex.Matches(depOrders, @"IsDirectBuyoutChannelAllowedOnLiveSettlement\(").Count == 2,
                "DepositOrders.cs must keep exact count=2 calls to IsDirectBuyoutChannelAllowedOnLiveSettlement.");

            string diffSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SettlementDiffVerifier.cs"));
            Assert(diffSrc.Contains("PriorWorkplaces=[", StringComparison.Ordinal) &&
                   diffSrc.Contains("no engine dry-run", StringComparison.Ordinal),
                "SettlementDiffVerifier must include prior workplace snapshot on policy updates.");

            var checks = new (string Rel, int Cap, bool ExpectCrlf)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.City.cs", 970, false),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/SettlementAndEconomyToolDefs.cs", 970, true),
                ("src/HumankindArena.CliHost/ActionAvailabilityEvaluator.cs", 1000, true),
                ("src/HumankindArena.Contracts/SettlementUiInputs.cs", 500, false),
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs", 959, true),
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.Reservist.cs", 100, false),
                ("src/HumankindArena.CliHost/Panels/SettlementOperations.cs", 970, false),
                ("src/HumankindArena.CliHost/Panels/OccupationReading.cs", 970, false),
                ("src/HumankindArena.Orchestrator/Tools/Queues/QueueInputs.cs", 970, false),
                ("src/HumankindArena.CliHost/ActionAvailabilityDepositHelpers.cs", 970, false),
                ("src/HumankindArena.CliHost/DepositAvailability.cs", 970, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Validators/SettlementAndEconomyValidator.cs", 1000, true),
                ("src/HumankindLLMBridge/SandboxLegalityAccess.ProjectPopulation.cs", 1000, false),
                ("src/HumankindLLMBridge/Orders/DepositOrders.cs", 970, false),
                ("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.EnqueueDiag.cs", 970, false),
                ("src/HumankindArena.CliHost/Panels/InvestmentPanel.cs", 970, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SettlementDiffVerifier.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/Tests/SR18CityEconPatchTests.cs", 1000, false)
            };
            foreach (var (rel, cap, expectCrlf) in checks)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), $"{rel} must have 0 BOM.");
                bool hasCr = raw.Contains((byte)'\r');
                Assert(hasCr == expectCrlf, $"{rel} EOL mismatch (hasCr={hasCr}, expectCrlf={expectCrlf}).");
                string text = Encoding.UTF8.GetString(raw);
                int lines = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (cap {cap}).");
                if (rel.EndsWith(".City.cs", StringComparison.Ordinal))
                    Assert(!text.Contains(".Take(", StringComparison.Ordinal), $"{rel} must not contain .Take(.");
            }
        });
    }

    private static SettlementCompleteState CityWithJobs(
        ulong id, string name, string flags, (float A, float M) f, (float A, float M) i, (float A, float M) m, (float A, float M) s) =>
        new()
        {
            SettlementGuid = id, Name = name, Status = "City", CityFlags = flags,
            Workplaces = new List<WorkplaceSlotDto>
            {
                new() { WorkplaceType = "Food", AssignedPopulation = f.A, MaxSlots = f.M },
                new() { WorkplaceType = "Industry", AssignedPopulation = i.A, MaxSlots = i.M },
                new() { WorkplaceType = "Money", AssignedPopulation = m.A, MaxSlots = m.M },
                new() { WorkplaceType = "Science", AssignedPopulation = s.A, MaxSlots = s.M }
            }
        };

    private static JsonObject CloneParameters(string toolName)
    {
        var def = JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs[toolName].OpenAiDefinition)!.AsObject();
        return JsonSerializer.SerializeToNode(def["function"]!["parameters"])!.AsObject();
    }

    private static string[] ReadEnum(JsonObject parameters, string propName) =>
        parameters["properties"]![propName]!["enum"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray();

    private static EmpireCompleteHumanView BaseView(int seat, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, GameId = "sr18-g", LoadId = "sr18-l", Turn = turn, SandboxFrame = frame,
            WorldWidth = 40, WorldHeight = 40, IsAlive = true, BridgeVersion = ArenaRelease.Current, NumberOfMajorEmpires = 4
        },
        EraAndCulture = new EraAndCultureState { CurrentEraIndex = 4, CurrentFactionName = "TestFaction" },
        Economy = new EconomyAndResourcesState { MoneyStock = 500f, InfluenceStock = 500f },
        Military = new MilitaryCompleteState(),
        Diplomacy = new DiplomacyCompleteState(),
        Technology = new TechnologyCompleteState(),
        CultureAndCivics = new CultureAndCivicsState(),
        WondersAndProjects = new WondersAndProjectsState(),
        Settlements = new List<SettlementCompleteState>()
    };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
