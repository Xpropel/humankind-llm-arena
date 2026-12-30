using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class MR05DynamicEconomyDiplomacySchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        static JsonObject CloneSpec(string toolName) =>
            (JsonObject)JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs[toolName].OpenAiDefinition)!;

        static List<string> ReadEnum(JsonObject tool, string propName) =>
            tool["function"]!["parameters"]!["properties"]![propName]!["enum"]!
                .AsArray().Select(n => n!.GetValue<string>()).ToList();

        static List<string> ReadStaticEnum(string toolName, string propName) =>
            JsonSerializer.SerializeToElement(TurnToolCatalog.AllSpecs[toolName].OpenAiDefinition)
                .GetProperty("function").GetProperty("parameters").GetProperty("properties")
                .GetProperty(propName).GetProperty("enum")
                .EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToList();

        static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "src", "HumankindArena.Orchestrator", "Tools", "InspectionAndMetaToolHandler.cs")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            dir = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "src", "HumankindArena.Orchestrator", "Tools", "InspectionAndMetaToolHandler.cs")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }

        static EmpireCompleteHumanView BuildBaseView(string bridgeVersion = "0.6.20") => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = bridgeVersion,
                GameId = "mr05-game",
                LoadId = "mr05-load",
                EmpireIndex = 0,
                NumberOfMajorEmpires = 4,
                Turn = 40,
                SandboxFrame = 100,
                WorldWidth = 30,
                WorldHeight = 20,
                IsAlive = true,
                EmpireInfo = new EmpireInfoExtraDto(),
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, IsSelf = true },
                    new() { EmpireIndex = 1 },
                    new() { EmpireIndex = 2 }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 2,
                AffinityOrientation = "Scientist"
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 500f,
                MoneyStockExact = 500m,
                InfluenceStock = 250f,
                InfluenceStockExact = 250m
            },
            Map = new MapVisionState { HexTilesIncluded = true },
            Diplomacy = new DiplomacyCompleteState { GrievanceViewerEmpireIndex = 0 },
            WondersAndProjects = new WondersAndProjectsState(),
            Technology = new TechnologyCompleteState { QueueObserved = true },
            UnavailableSections = new List<string>()
        };

        static SettlementCompleteState MakeCity(ulong guid, string name) => new()
        {
            SettlementGuid = guid,
            Name = name,
            Status = "City",
            IsAbleToProduce = true,
            BuiltInfrastructuresObserved = true,
            BuiltInfrastructures = new List<BuiltInfrastructureDto>(),
            AbsorbableCities = new List<MergeCityOptionDto>(),
            PurchasableTerritories = new List<BuyTerritoryOptionDto>(),
            ConstructionQueue = new List<QueuedConstructionDto>(),
            ObservedConstructionQueueLength = 0,
            AvailableConstructions = new List<AvailableConstructionDto>(),
            DepositDevelopmentOptions = new List<DepositDevelopmentOptionDto>(),
            SettlementActionSummaries = new List<SettlementActionSummaryDto>()
        };

        run("MR05-1: EnrichCityAdmin narrows per call from live city eligibility and keeps AllSpecs immutable", () =>
        {
            var view = BuildBaseView();
            var c1 = MakeCity(1001, "Alpha");
            c1.ProcessionAction = new SettlementActionDto { ActionName = "Procession", IsAvailable = true, MoneyCostExact = 50m, RemainingCooldown = 0 };
            c1.InquisitionAction = new SettlementActionDto { ActionName = "Inquisition", IsAvailable = false, RemainingCooldown = 4 };
            c1.BanishAction = new SettlementActionDto { ActionName = "Banish", IsAvailable = true, MoneyCostExact = 9999m, RemainingCooldown = 0 };
            c1.SacrificeAction = new SettlementActionDto { ActionName = "Sacrifice", IsAvailable = false, RemainingCooldown = 0 };
            c1.SettlementActionSummaries.Add(new SettlementActionSummaryDto { OperationName = "liberate", AvailabilityKnown = true, CanDoNow = false, IsAvailable = false });
            view.Settlements.Add(c1);

            var singleTool = CloneSpec("city_admin");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { singleTool }, view);
            var ops1 = ReadEnum(singleTool, "op");
            Assert(ops1.Contains("procession") && ops1.Contains("policy"), "Ready procession and policy must remain.");
            Assert(!ops1.Contains("inquisition") && !ops1.Contains("banish") && !ops1.Contains("sacrifice"), "Cooldown/unaffordable/unavailable timed ops must be pruned.");
            Assert(!ops1.Contains("change_capital") && !ops1.Contains("merge_city"), "Single city cannot change_capital or merge_city.");
            Assert(!ops1.Contains("buy_territory") && !ops1.Contains("liberate") && !ops1.Contains("unclaim_wonder") && !ops1.Contains("remove_improvement"),
                "Ineligible city_admin ops must be pruned on complete single-city state.");

            // Two cities + cooldown > 0 vs == 0 + releasable wonder + built improvement
            var c2 = MakeCity(1002, "Beta");
            c2.ProcessionAction = new SettlementActionDto { ActionName = "Procession", IsAvailable = false };
            c2.InquisitionAction = new SettlementActionDto { ActionName = "Inquisition", IsAvailable = false };
            c2.BanishAction = new SettlementActionDto { ActionName = "Banish", IsAvailable = false };
            c2.SacrificeAction = new SettlementActionDto { ActionName = "Sacrifice", IsAvailable = false };
            c2.SettlementActionSummaries.Add(new SettlementActionSummaryDto { OperationName = "liberate", AvailabilityKnown = true, CanDoNow = false, IsAvailable = false });
            c2.BuiltInfrastructures.Add(new BuiltInfrastructureDto { FamilyName = "FamA", DefinitionName = "Imp_A", IsLastOfFamily = true });
            c2.AbsorbableCities.Add(new MergeCityOptionDto { TargetCityGuid = 1001, CanMergeNow = true });
            c2.PurchasableTerritories.Add(new BuyTerritoryOptionDto { TerritoryIndex = 7, CanBuyNow = true });
            view.Settlements.Add(c2);
            view.Meta.EmpireInfo.ChangeCapitalRemainingCooldown = 3;
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Test",
                Status = "Claimed",
                IsClaimedByViewer = true,
                ClaimerEmpireIndex = 0,
                ClaimedByEmpireIndex = 0,
                IsBuilt = false,
                IsInConstruction = false,
                BuiltTileIndex = -1,
                UnclaimAvailabilityKnown = true,
                CanUnclaimNow = true
            });

            var cdTool = CloneSpec("city_admin");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { cdTool }, view);
            var opsCd = ReadEnum(cdTool, "op");
            Assert(!opsCd.Contains("change_capital"), "Active ChangeCapitalRemainingCooldown > 0 must hide change_capital.");
            Assert(opsCd.Contains("merge_city") && opsCd.Contains("buy_territory") && opsCd.Contains("unclaim_wonder") && opsCd.Contains("remove_improvement"),
                "Eligible merge_city, buy_territory, unclaim_wonder, and remove_improvement must appear.");

            view.Meta.EmpireInfo.ChangeCapitalRemainingCooldown = 0;
            var readyTool = CloneSpec("city_admin");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { readyTool }, view);
            Assert(ReadEnum(readyTool, "op").Contains("change_capital"), "Cooldown == 0 with 2 cities must expose change_capital.");

            // Unobserved BuiltInfrastructures fails open for remove_improvement.
            c2.BuiltInfrastructuresObserved = false;
            c2.BuiltInfrastructures.Clear();
            var openTool = CloneSpec("city_admin");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { openTool }, view);
            Assert(ReadEnum(openTool, "op").Contains("remove_improvement"), "Unobserved BuiltInfrastructures must fail open.");

            Assert(ReadStaticEnum("city_admin", "op").SequenceEqual(SimulationOrderToolHandler.CityAdminOps),
                "TurnToolCatalog.AllSpecs['city_admin'] static enum must remain untouched (11 ops).");
        });

        run("MR05-2: city_queue.op narrows move/remove/shared/leave_shared/start_shared and fails open when unobserved", () =>
        {
            var view = BuildBaseView();
            var city = MakeCity(2001, "QueueCity");
            view.Settlements.Add(city);

            var emptyQ = CloneSpec("city_queue");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { emptyQ }, view);
            var ops0 = ReadEnum(emptyQ, "op");
            Assert(ops0.SequenceEqual(new[] { "add", "top" }), $"Expected [add, top] for empty queue without shared projects, got [{string.Join(",", ops0)}].");

            city.ConstructionQueue.Add(new QueuedConstructionDto { QueueIndex = 0, ConstructionId = 10, Category = "ExtensionDistrict" });
            city.ObservedConstructionQueueLength = 1;
            var oneQ = CloneSpec("city_queue");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { oneQ }, view);
            var ops1 = ReadEnum(oneQ, "op");
            Assert(ops1.Contains("remove") && !ops1.Contains("move") && !ops1.Contains("leave_shared"), "Queue length 1 must allow remove but not move or leave_shared.");

            city.ConstructionQueue.Add(new QueuedConstructionDto { QueueIndex = 1, ConstructionId = 11, Category = "EmpireWideConstructionParticipation" });
            city.ObservedConstructionQueueLength = 2;
            view.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                EmpireIndex = 0,
                IsAllocated = true,
                Status = "InConstruction",
                DefinitionName = "Shared_Project"
            });
            var twoQ = CloneSpec("city_queue");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { twoQ }, view);
            var ops2 = ReadEnum(twoQ, "op");
            Assert(ops2.Contains("move") && ops2.Contains("remove") && ops2.Contains("shared") && ops2.Contains("leave_shared"),
                "Queue length 2 with active EWC & participation must expose move, remove, shared, and leave_shared.");

            // Mismatch between ObservedConstructionQueueLength and Count fails open for move/remove/leave_shared.
            city.ConstructionQueue.Clear();
            city.ObservedConstructionQueueLength = 3;
            var unknownQ = CloneSpec("city_queue");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { unknownQ }, view);
            var opsU = ReadEnum(unknownQ, "op");
            Assert(opsU.Contains("move") && opsU.Contains("remove") && opsU.Contains("leave_shared"), "Unobserved queue mismatch must fail open.");
        });

        run("MR05-3: city_buyout.mode narrows from live queue Presentation and fails open when null", () =>
        {
            var view = BuildBaseView();
            var city = MakeCity(3001, "BuyCity");
            city.ConstructionQueue.Add(new QueuedConstructionDto
            {
                QueueIndex = 0,
                ConstructionId = 50,
                Presentation = new QueuePresentationDto
                {
                    MoneyAllowed = true,
                    MoneyAffordable = true,
                    PopulationAllowed = true,
                    PopulationAffordable = true,
                    InfluenceAllowed = false,
                    InfluenceAffordable = false
                }
            });
            city.ObservedConstructionQueueLength = 1;
            view.Settlements.Add(city);

            var t1 = CloneSpec("city_buyout");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { t1 }, view);
            Assert(ReadEnum(t1, "mode").SequenceEqual(new[] { "money", "pop" }), "Only money and pop should be offered.");

            // Global BuyoutWithPopulation block hides pop.
            view.Meta.BlockedEmpireActions.Add(new BlockedEmpireActionDto { ActionTypeName = "BuyoutWithPopulation", FailureFlags = "ActionProhibited" });
            var t2 = CloneSpec("city_buyout");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { t2 }, view);
            Assert(ReadEnum(t2, "mode").SequenceEqual(new[] { "money" }), "Globally prohibited population buyout must hide pop.");

            // Null Presentation fails open to all 3 modes.
            city.ConstructionQueue[0].Presentation = null;
            var t3 = CloneSpec("city_buyout");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { t3 }, view);
            Assert(ReadEnum(t3, "mode").SequenceEqual(new[] { "money", "pop", "influence" }), "Null Presentation must fail open.");
        });

        run("MR05-4: develop_deposit.op and currency narrow from PowerInvestor and deposit flags", () =>
        {
            var view = BuildBaseView();
            view.EraAndCulture.AffinityOrientation = "Builder";
            var city = MakeCity(4001, "DepCity");
            city.DepositDevelopmentOptions.Add(new DepositDevelopmentOptionDto
            {
                TileIndex = 12,
                DepositIndex = 1,
                ExtractorDefinitionName = "Extractor_Iron",
                AlreadyExtracted = false,
                CanBuyWithMoney = true,
                CanAffordMoney = true,
                CanBuyWithInfluence = false,
                CanAffordInfluence = false,
                CanBuyWithPopulation = false,
                CanAffordPopulation = false
            });
            view.Settlements.Add(city);

            var t = CloneSpec("develop_deposit");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { t }, view);
            Assert(ReadEnum(t, "op").SequenceEqual(new[] { "buyout" }), "Non-Merchant affinity must hide invest.");
            Assert(ReadEnum(t, "currency").SequenceEqual(new[] { "Money" }), "Only affordable Money deposit buyout should appear.");

            // Null deposit list fails open.
            city.DepositDevelopmentOptions = null!;
            var tOpen = CloneSpec("develop_deposit");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { tOpen }, view);
            Assert(ReadEnum(tOpen, "op").SequenceEqual(new[] { "invest", "buyout" }) &&
                   ReadEnum(tOpen, "currency").SequenceEqual(new[] { "Money", "Influence", "Population" }),
                "Null DepositDevelopmentOptions must fail open.");
        });

        run("MR05-5: research_queue.op narrows from queue length and fails open when unobserved", () =>
        {
            var view = BuildBaseView();
            view.Technology.AllTechnologies.Add(new TechnologyNodeDto { DefinitionName = "Tech_A", State = "Available", IsInQueue = false });

            var t0 = CloneSpec("research_queue");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { t0 }, view);
            Assert(ReadEnum(t0, "op").SequenceEqual(new[] { "add", "top" }), "Empty research queue should offer add/top only.");

            view.Technology.Queue.Add(new QueuedTechnologyDto { QueueIndex = 0, DefinitionName = "Tech_Q0" });
            var t1 = CloneSpec("research_queue");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { t1 }, view);
            Assert(ReadEnum(t1, "op").SequenceEqual(new[] { "add", "top", "remove" }), "Single queued tech should offer remove but not move.");

            view.Technology.Queue.Add(new QueuedTechnologyDto { QueueIndex = 1, DefinitionName = "Tech_Q1" });
            var t2 = CloneSpec("research_queue");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { t2 }, view);
            Assert(ReadEnum(t2, "op").SequenceEqual(new[] { "add", "top", "move", "remove" }), "Two queued techs should offer all 4 ops.");

            view.Technology.Queue.Clear();
            view.Technology.QueueObserved = false;
            var tOpen = CloneSpec("research_queue");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { tOpen }, view);
            Assert(ReadEnum(tOpen, "op").SequenceEqual(new[] { "add", "top", "move", "remove" }), "QueueObserved=false must fail open.");
        });

        run("MR05-6: diplomacy.currency preserves zero-stock currency when GiftDraft needs clearing (amount=0)", () =>
        {
            var view = BuildBaseView();
            view.Economy.MoneyStock = 0f;
            view.Economy.MoneyStockExact = 0m;
            view.Economy.InfluenceStock = 120f;
            view.Economy.InfluenceStockExact = 120m;
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherIsAlive = true
            });

            var noDraft = CloneSpec("diplomacy");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { noDraft }, view);
            Assert(ReadEnum(noDraft, "currency").SequenceEqual(new[] { "Influence" }), "Zero Money stock with no draft must narrow to Influence.");

            view.Diplomacy.MajorRelations[0].GiftDraft = new OwnGiftDraftDto { Sender = 0, Recipient = 1, Money = 25m, Influence = 0m };
            var withDraft = CloneSpec("diplomacy");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { withDraft }, view);
            Assert(ReadEnum(withDraft, "currency").SequenceEqual(new[] { "Money", "Influence" }),
                "Zero Money stock with active Money GiftDraft must keep Money so amount=0 can clear it.");

            view.Diplomacy.MajorRelations[0].GiftDraft = null;
            view.Economy.MoneyStock = null;
            view.Economy.MoneyStockExact = null;
            var unknownStock = CloneSpec("diplomacy");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { unknownStock }, view);
            Assert(ReadEnum(unknownStock, "currency").SequenceEqual(new[] { "Money", "Influence" }), "Unknown stock must fail open.");
        });

        run("MR05-7: grievance.action exposes *_all only when >=2 actionable grievances share one offender", () =>
        {
            var view = BuildBaseView();
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 1, OtherIsAlive = true, IsFullyKnown = true, DiplomaticState = "Peace", IsAtWar = false });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 2, OtherIsAlive = true, IsFullyKnown = true, DiplomaticState = "Peace", IsAtWar = false });
            view.Diplomacy.MajorRelations[0].GrievanceOpportunities.Add(new GrievanceOpportunityDto { GrievanceIndex = 1, Action = GrievanceBatch.Demand, IsAvailable = true, NumberOfUsableGrievances = 1, TurnObserved = 40 });
            view.Diplomacy.MajorRelations[0].GrievanceOpportunities.Add(new GrievanceOpportunityDto { GrievanceIndex = 1, Action = GrievanceBatch.Renounce, IsAvailable = true, NumberOfUsableGrievances = 1, TurnObserved = 40 });
            view.Diplomacy.MajorRelations[1].GrievanceOpportunities.Add(new GrievanceOpportunityDto { GrievanceIndex = 2, Action = GrievanceBatch.Demand, IsAvailable = true, NumberOfUsableGrievances = 1, TurnObserved = 40 });
            view.Diplomacy.Grievances.Add(new GrievanceDto { Index = 1, AggrievedEmpireIndex = 0, OffenderEmpireIndex = 1, Status = "Active", LinkedDemandIndex = -1, TurnCreated = 40 });
            view.Diplomacy.Grievances.Add(new GrievanceDto { Index = 2, AggrievedEmpireIndex = 0, OffenderEmpireIndex = 2, Status = "Active", LinkedDemandIndex = -1, TurnCreated = 40 });

            var split = CloneSpec("grievance");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { split }, view);
            var splitActs = ReadEnum(split, "action");
            Assert(splitActs.SequenceEqual(new[] { "demand", "renounce" }), "1+1 grievances split across two offenders must NOT expose *_all.");

            view.Diplomacy.MajorRelations[0].GrievanceOpportunities.Add(new GrievanceOpportunityDto { GrievanceIndex = 3, Action = GrievanceBatch.Demand, IsAvailable = true, NumberOfUsableGrievances = 1, TurnObserved = 40 });
            view.Diplomacy.Grievances.Add(new GrievanceDto { Index = 3, AggrievedEmpireIndex = 0, OffenderEmpireIndex = 1, Status = "Active", LinkedDemandIndex = -1, TurnCreated = 40 });
            var sameOffender = CloneSpec("grievance");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { sameOffender }, view);
            var sameActs = ReadEnum(sameOffender, "action");
            Assert(sameActs.SequenceEqual(new[] { "demand", "renounce", "demand_all" }), "2 demandable grievances against one offender must expose demand_all only.");
        });

        run("MR05-8: trade_buy narrows op/category strictly from visible met offers vs owned licenses", () =>
        {
            var view = BuildBaseView();
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherIsAlive = true,
                ExternalTrade = new TradePartnerStateDto
                {
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new() { ResourceName = "Silk", IsStrategic = false, AvailableCount = 2, PurchasedCount = 0, AffordableCount = 2, MoneyCostExact = 50m, IncreaseTradeFailures = "None", DecreaseTradeFailures = "None" }
                    }
                }
            });
            // Unmet E3 offer must be ignored.
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3,
                OtherIsAlive = true,
                ExternalTrade = new TradePartnerStateDto
                {
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new() { ResourceName = "Iron", IsStrategic = true, AvailableCount = 2, PurchasedCount = 1, AffordableCount = 1, MoneyCostExact = 50m, IncreaseTradeFailures = "None", DecreaseTradeFailures = "None" }
                    }
                }
            });

            var tool = CloneSpec("trade_buy");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { tool }, view);
            Assert(ReadEnum(tool, "op").SequenceEqual(new[] { "buy" }), "Only buy should appear (E3 owned license is unmet).");
            Assert(ReadEnum(tool, "category").SequenceEqual(new[] { "Luxury" }), "Only Luxury category is buyable from met E1.");
        });

        run("MR05-9: map_ping.op narrows withdraw/acknowledge from own vs received pings", () =>
        {
            var view = BuildBaseView();
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 1, OtherIsAlive = true, IsFullyKnown = true });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 5, Column = 5, Row = 0, VisibilityState = "LiveVisible" });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 6, Column = 6, Row = 0, VisibilityState = "LiveVisible" });
            view.Map.MapPings = new PlayerPingsDto
            {
                GameId = "mr05-game",
                LoadId = "mr05-load",
                ViewerEmpireIndex = 0,
                Turn = 40,
                Frame = 100,
                Contents = new List<string> { "Attack", "Defend" },
                TargetFilters = new List<string> { "AllMajorEmpires" },
                Items = new List<PlayerPingDto>()
            };

            var t0 = CloneSpec("map_ping");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { t0 }, view);
            Assert(ReadEnum(t0, "op").SequenceEqual(new[] { "create" }), "No pings should expose create only.");

            string refOwn = PlayerPingScope.Reference("mr05-game", "mr05-load", 40, 0, 0, 0, 5, "Attack", "i1");
            view.Map.MapPings.Items.Add(new PlayerPingDto { SourceEmpireIndex = 0, Content = "Attack", TileIndex = 5, Reference = refOwn });
            var tOwn = CloneSpec("map_ping");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { tOwn }, view);
            Assert(ReadEnum(tOwn, "op").SequenceEqual(new[] { "create", "withdraw" }), "Own ping only should expose create and withdraw.");

            string refOther = PlayerPingScope.Reference("mr05-game", "mr05-load", 40, 0, 1, 1, 6, "Defend", "i2");
            view.Map.MapPings.Items.Add(new PlayerPingDto { SourceEmpireIndex = 1, Content = "Defend", TileIndex = 6, Reference = refOther });
            var tBoth = CloneSpec("map_ping");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { tBoth }, view);
            Assert(ReadEnum(tBoth, "op").SequenceEqual(new[] { "create", "withdraw", "acknowledge" }), "Own + received pings must expose all 3 ops.");
        });

        run("MR05-10: use_affinity fallback narrows to single matching ability when AffinityOrientation is known", () =>
        {
            var expected = new (string Orientation, string Ability, string Param)[]
            {
                ("Scientist", "scientist_science_mode", "cityId"),
                ("Builder", "builder_industry_mode", "cityId"),
                ("Agrarian", "agrarian_steal_pop", "cityId"),
                ("Militarist", "militarist_raise_militia", "cityId"),
                ("Aesthete", "aesthete_culture_bomb", "territoryId"),
                ("Expansionist", "expansionist_annex", "armyId"),
                ("Merchant", "merchant_power_investor", "x")
            };

            var method = typeof(TurnToolCatalog).GetMethod(
                "AffinityDefinition",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert(method != null, "TurnToolCatalog.AffinityDefinition must exist.");
            var template = TurnToolCatalog.AllSpecs["use_affinity"];

            foreach (var (orientation, ability, param) in expected)
            {
                var view = BuildBaseView();
                view.EraAndCulture.AffinityOrientation = orientation;
                view.EraAndCulture.AffinityTargets = null;
                view.EraAndCulture.PowerInvestor = null;

                object defObj = method!.Invoke(null, new object[] { template, view })!;
                var node = JsonSerializer.SerializeToNode(defObj)!.AsObject();
                var props = node["function"]!["parameters"]!["properties"]!.AsObject();
                var abilities = props["ability"]!["enum"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
                Assert(abilities.SequenceEqual(new[] { ability }), $"Orientation {orientation} must narrow fallback to [{ability}].");
                Assert(props.ContainsKey(param), $"Fallback for {orientation} must retain target param {param}.");
            }

            // Unknown orientation fails open to the full 7-ability template.
            var unknownView = BuildBaseView();
            unknownView.EraAndCulture.AffinityOrientation = string.Empty;
            unknownView.EraAndCulture.AffinityTargets = null;
            unknownView.EraAndCulture.PowerInvestor = null;
            object unknownDef = method!.Invoke(null, new object[] { template, unknownView })!;
            var unknownNode = JsonSerializer.SerializeToNode(unknownDef)!.AsObject();
            var unknownAbilities = unknownNode["function"]!["parameters"]!["properties"]!["ability"]!["enum"]!
                .AsArray().Select(n => n!.GetValue<string>()).ToList();
            Assert(unknownAbilities.Count == 7, "Unknown AffinityOrientation must fail open to all 7 abilities.");

            // Static template must keep all 7 abilities verbatim.
            Assert(ReadStaticEnum("use_affinity", "ability").Count == 7,
                "TurnToolCatalog.AllSpecs['use_affinity'] must keep all 7 static abilities.");
        });

        run("MR05-11: ApplyDynamicSchemas clones palette entries and never mutates TurnToolCatalog.AllSpecs", () =>
        {
            var view = BuildBaseView();
            view.Settlements.Add(MakeCity(5001, "CloneCity"));
            var palette = new DynamicToolPaletteSnapshot
            {
                ActiveToolNames = new List<string> { "city_admin", "city_queue", "research_queue", "diplomacy" },
                OpenAiTools = new List<object>
                {
                    TurnToolCatalog.AllSpecs["city_admin"].OpenAiDefinition,
                    TurnToolCatalog.AllSpecs["city_queue"].OpenAiDefinition,
                    TurnToolCatalog.AllSpecs["research_queue"].OpenAiDefinition,
                    TurnToolCatalog.AllSpecs["diplomacy"].OpenAiDefinition
                }
            };
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(palette, view);
            Assert(!ReferenceEquals(palette.OpenAiTools[0], TurnToolCatalog.AllSpecs["city_admin"].OpenAiDefinition),
                "ApplyDynamicSchemas must replace palette entries with clones.");
            Assert(ReadStaticEnum("city_admin", "op").Count == 11, "Static city_admin enum must stay 11.");
            Assert(ReadStaticEnum("city_queue", "op").Count == 7, "Static city_queue enum must stay 7.");
            Assert(ReadStaticEnum("research_queue", "op").Count == 4, "Static research_queue enum must stay 4.");
            var minorTreaty = JsonSerializer.SerializeToElement(TurnToolCatalog.AllSpecs["minor_action"].OpenAiDefinition)
                .GetProperty("function").GetProperty("parameters").GetProperty("properties").GetProperty("treaty");
            Assert(!minorTreaty.TryGetProperty("enum", out _), "minor_action.treaty must stay without enum.");
        });

        run("MR05-12: Splits <=550L, hiddenWonder opaque wording (MR04 P2-4), and ancestor ReparsePoint check (MR04 P2-6)", () =>
        {
            string root = FindRepoRoot();
            string[] splitFiles =
            {
                "src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.cs",
                "src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.ViewPanel.cs",
                "src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.BattlePreflight.cs"
            };
            foreach (string rel in splitFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing split partial: {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= 550, $"{rel} has {lines} lines (must be <= 550).");
            }

            string[] mr05Files =
            {
                "src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.cs",
                "src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.Economy.cs",
                "src/HumankindArena.Orchestrator/Tools/Catalog/SettlementAndEconomyToolDefs.cs",
                "src/HumankindArena.Orchestrator/Tools/Catalog/DiplomacyAndSocietyToolDefs.cs",
                "src/HumankindArena.Orchestrator/Tools/Catalog/AffinityPalette.cs",
                "src/HumankindArena.CliHost/Panels/ResearchTreePanel.cs",
                "src/HumankindLLMBridge/Orders/Mr03NativeExtrasPreviews.cs"
            };
            foreach (string rel in mr05Files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= 970, $"{rel} has {lines} lines (must be <= 970).");
            }

            string mr03Src = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "Mr03NativeExtrasPreviews.cs"));
            Assert(!mr03Src.Contains("requested wonder is not visible", StringComparison.OrdinalIgnoreCase) &&
                   mr03Src.Contains("DefinitionNotFound: constructible definition was not found.", StringComparison.Ordinal),
                "Mr03NativeExtrasPreviews must return uniform opaque DefinitionNotFound message for hidden wonders.");

            string researchPanelSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "ResearchTreePanel.cs"));
            Assert(researchPanelSrc.Contains("HasReparsePointInPath", StringComparison.Ordinal) &&
                   researchPanelSrc.Contains("cursor.Parent", StringComparison.Ordinal) &&
                   researchPanelSrc.Contains("FileAttributes.ReparsePoint", StringComparison.Ordinal),
                "ResearchTreePanel.TryLoadOfflineSidecar must walk ancestor directories for FileAttributes.ReparsePoint.");

            string tempDir = Path.Combine(Path.GetTempPath(), "mr05_sidecar_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string subDir = Path.Combine(tempDir, "empire_0");
                Directory.CreateDirectory(subDir);
                var payload = new AllTechnologiesSnapshotDto { GameId = "g", LoadId = "l", Turn = 1, EmpireIndex = 0, SandboxFrame = 1 };
                File.WriteAllText(Path.Combine(subDir, "tech-tree.json"), JsonSerializer.Serialize(payload));
                Assert(EnginePanelInspector.TryLoadOfflineSidecar<AllTechnologiesSnapshotDto>(subDir, "tech-tree.json", out var loaded, out var name) &&
                       loaded != null && name == "tech-tree.json",
                    "TryLoadOfflineSidecar must load a valid non-symlinked sidecar.");
                Assert(!EnginePanelInspector.TryLoadOfflineSidecar<AllTechnologiesSnapshotDto>(subDir, "../tech-tree.json", out _, out _),
                    "TryLoadOfflineSidecar must reject parent traversal.");
                Assert(!EnginePanelInspector.TryLoadOfflineSidecar<AllTechnologiesSnapshotDto>(subDir, "sub/tech-tree.json", out _, out _),
                    "TryLoadOfflineSidecar must reject directory separators.");

                string linkDir = Path.Combine(tempDir, "linked_empire_0");
                bool createdLink = false;
                try
                {
                    Directory.CreateSymbolicLink(linkDir, subDir);
                    createdLink = true;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is PlatformNotSupportedException)
                {
                }
                if (createdLink)
                {
                    Assert(!EnginePanelInspector.TryLoadOfflineSidecar<AllTechnologiesSnapshotDto>(linkDir, "tech-tree.json", out _, out _),
                        "TryLoadOfflineSidecar must reject symlinked directory.");
                }
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        });
    }
}
