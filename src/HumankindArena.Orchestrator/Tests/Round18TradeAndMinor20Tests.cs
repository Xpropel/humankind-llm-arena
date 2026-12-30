using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static class Round18TradeAndMinor20Tests
{
    private const int ViewerSeat = 0;
    private const int MajorPartnerSeat = 2;
    private const int KnownMinorSeat = 4;
    private const int UnmetMinorSeat = 5;
    private const string GameId = "r18-trade-minor-20";

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(typeof(Round18TradeAndMinor20Tests).Assembly.Location) ?? string.Empty })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string StripCSharpComments(string src)
    {
        string noBlock = Regex.Replace(src, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        return Regex.Replace(noBlock, @"//[^\r\n]*", string.Empty);
    }

    private static EmpireCompleteHumanView BuildMinorTradeView(bool updated = false, int minorPurchased = 0, decimal unitPrice = 50m, int affordable = 2)
    {
        var minorOffer = new TradedResourceOfferDto
        {
            ResourceName = "Luxury12",
            ResourceType = "Resource12",
            LocalizedName = "Sage",
            IsStrategic = false,
            AvailableCount = 2,
            PurchasedCount = updated ? minorPurchased : 0,
            AffordableCount = updated ? Math.Max(0, 2 - minorPurchased) : affordable,
            SharedCount = 0,
            MoneyCostExact = unitPrice,
            MoneyCost = (float)unitPrice,
            IncreaseTradeFailures = "None",
            DecreaseTradeFailures = "None",
            IsSharedExchange = false,
            ExchangeRoadStatus = "Active",
            NativeDeliveredAccessCount = updated ? (decimal)minorPurchased : 0m,
            ValidAccesses = updated && minorPurchased > 0
                ? new List<TradeResourceSourceDto> { new() { Value = minorPurchased } }
                : new List<TradeResourceSourceDto>(),
            FrozenAccesses = new List<TradeResourceSourceDto>()
        };
        var minorTrade = new TradePartnerStateDto
        {
            RoadStatus = "Active",
            TradeFailureFlags = "None",
            IsLuxuryTradeAllowed = true,
            IsStrategicTradeAllowed = false,
            LuxuryCatalogVisible = true,
            StrategicCatalogVisible = true,
            CurrentUpkeep = updated ? 6.5f : 0f,
            CurrentUpkeepExact = updated ? 6.5m : 0m,
            HasSharedResourcesDescriptor = false,
            Offers = new List<TradedResourceOfferDto> { minorOffer }
        };
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = ArenaRelease.Current,
                GameId = GameId,
                LoadId = "load-r18-minor",
                SandboxFrame = updated ? 401 : 400,
                Turn = 40,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                EmpireIndex = ViewerSeat,
                NumberOfMajorEmpires = 4,
                EmpireName = "Babylonians",
                IsAlive = true,
                FameLeaderboardEnabled = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = ViewerSeat, IsSelf = true, EmpireName = "Babylonians", IsAlive = true, EraIndex = 1 },
                    new() { EmpireIndex = MajorPartnerSeat, IsSelf = false, EmpireName = "Nubians", IsAlive = true, EraIndex = 1 }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 1,
                CurrentFactionName = "Civilization_Era1_Babylon",
                CurrentFactionLocalizedName = "Babylonians"
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = updated ? 450f : 500f,
                MoneyStockExact = updated ? 450m : 500m,
                MoneyNet = updated ? 13.5f : 20f,
                MoneyNetExact = updated ? 13.5m : 20m,
                InfluenceStock = 100f,
                InfluenceStockExact = 100m,
                TradeUpkeep = updated ? 16.5f : 10f,
                TradeUpkeepExact = updated ? 16.5m : 10m,
                Resources = new List<EmpireResourceStateDto>
                {
                    new()
                    {
                        Name = "Luxury12",
                        MapResourceName = "Resource12",
                        LocalizedName = "Sage",
                        IsStrategic = false,
                        HasAppeared = true,
                        IsDiscovered = true,
                        HaveGodAccess = false,
                        TotalAccessCount = updated ? (float)minorPurchased : 0f,
                        TotalAccessCountExact = updated ? (decimal)minorPurchased : 0m,
                        Receipt = new ResourceReceiptDto { Foreign = updated ? minorPurchased : 0 }
                    }
                }
            },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = ViewerSeat,
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = MajorPartnerSeat,
                        OtherEmpireName = "Nubians",
                        OtherIsAlive = true,
                        IsFullyKnown = true,
                        DiplomaticState = "Peace",
                        ExternalTrade = new TradePartnerStateDto
                        {
                            RoadStatus = "Active",
                            TradeFailureFlags = "None",
                            IsLuxuryTradeAllowed = true,
                            IsStrategicTradeAllowed = true,
                            LuxuryCatalogVisible = true,
                            StrategicCatalogVisible = true,
                            CurrentUpkeep = 10f,
                            CurrentUpkeepExact = 10m,
                            Offers = new List<TradedResourceOfferDto>()
                        }
                    }
                },
                KnownMinorFactions = new List<MinorFactionRelationDto>
                {
                    new()
                    {
                        MinorEmpireIndex = KnownMinorSeat,
                        Name = "Olmecs",
                        Status = "Zenith",
                        EraIndex = 1,
                        CurrentPermission = "AllowInvestment, TradeResources",
                        ExternalTrade = minorTrade
                    }
                },
                TradeNetwork = new ViewerTradeNetworkDto
                {
                    ViewerEmpireIndex = ViewerSeat,
                    ActiveTradeRoutes = new List<TradeRouteDetailDto>
                    {
                        new()
                        {
                            OriginEmpireIndex = KnownMinorSeat,
                            DestinationEmpireIndex = ViewerSeat,
                            DepositOwnerIndex = KnownMinorSeat,
                            ResourceType = "Resource12",
                            ResourceName = "Luxury12",
                            TradedAccessCount = updated ? minorPurchased : 0,
                            DeliveredAccessCount = updated ? (decimal)minorPurchased : 0m,
                            LinkUpkeepExact = updated ? 6.5m : 0m,
                            PartnerLinkUpkeepExact = updated ? 6.5m : 0m,
                            TradeRoadStatus = "Active"
                        }
                    }
                }
            }
        };
    }

    private static bool BoundaryAccepts(EmpireCompleteHumanView view)
    {
        try
        {
            PlayerViewBoundary.Check(view, ViewerSeat, view.Meta.GameId, view.Meta.Turn);
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    private static bool HasPeMember(string dllPath, string fullTypeName, string memberName, bool isMethod)
    {
        if (!File.Exists(dllPath)) return true; // Skip gracefully if managed DLL absent in stripped CI
        using var stream = File.OpenRead(dllPath);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        foreach (var tdHandle in reader.TypeDefinitions)
        {
            var td = reader.GetTypeDefinition(tdHandle);
            string ns = reader.GetString(td.Namespace);
            string name = reader.GetString(td.Name);
            string full = string.IsNullOrEmpty(ns) ? name : ns + "." + name;
            if (!string.Equals(full, fullTypeName, StringComparison.Ordinal)) continue;
            if (isMethod)
            {
                foreach (var mh in td.GetMethods())
                    if (string.Equals(reader.GetString(reader.GetMethodDefinition(mh).Name), memberName, StringComparison.Ordinal))
                        return true;
            }
            else
            {
                foreach (var fh in td.GetFields())
                    if (string.Equals(reader.GetString(reader.GetFieldDefinition(fh).Name), memberName, StringComparison.Ordinal))
                        return true;
            }
            return false;
        }
        return false;
    }

    internal static void Register(Action<string, Action> run, Action<bool, string> assert)
    {
        run("R18-1: Minor Faction (A-04) end-to-end trading parity across DTO, TradeBinding, ResourceLedger, Validator, Translator, TradeEvidence, Boundary & Panels with strict unmet-minor FoW rejection", () =>
        {
            // DTO default & JSON round-trip
            var emptyMinor = JsonSerializer.Deserialize<MinorFactionRelationDto>("{}")!;
            assert(emptyMinor.ExternalTrade == null, "MinorFactionRelationDto.ExternalTrade must default to null.");

            var before = BuildMinorTradeView(updated: false);
            var after = BuildMinorTradeView(updated: true, minorPurchased: 1);
            assert(BoundaryAccepts(before) && BoundaryAccepts(after),
                "Minor trade views must pass PlayerViewBoundary.");

            // ActionAvailabilityEvaluator: trade_buy must remain mounted when MajorRelations is empty
            // as long as a met Minor Faction has an adjustable live offer, and hide when both are empty.
            var minorOnlyView = BuildMinorTradeView(updated: false);
            minorOnlyView.Diplomacy.MajorRelations.Clear();
            var (availMinorOnly, reasonMinorOnly) = ActionAvailabilityEvaluator.EvaluateToolAvailability("trade_buy", minorOnlyView);
            assert(availMinorOnly && reasonMinorOnly == "LiveOffer",
                $"trade_buy must mount when MajorRelations is empty and a met Minor Faction has live offers (got {availMinorOnly}, {reasonMinorOnly}).");
            var zeroPartnersView = BuildMinorTradeView(updated: false);
            zeroPartnersView.Diplomacy.MajorRelations.Clear();
            zeroPartnersView.Diplomacy.KnownMinorFactions.Clear();
            var (availNone, reasonNone) = ActionAvailabilityEvaluator.EvaluateToolAvailability("trade_buy", zeroPartnersView);
            assert(!availNone && reasonNone == "NoMetEmpires",
                $"trade_buy must hide when both MajorRelations and KnownMinorFactions are empty (got {availNone}, {reasonNone}).");

            // Contact predicates & unmet/corrupted minor rejection
            assert(DiplomaticViewerRules.KnowsMinor(before, KnownMinorSeat) &&
                   DiplomaticViewerRules.KnowsTradePartner(before, KnownMinorSeat) &&
                   !DiplomaticViewerRules.KnowsMinor(before, UnmetMinorSeat) &&
                   !DiplomaticViewerRules.KnowsTradePartner(before, UnmetMinorSeat) &&
                   !DiplomaticViewerRules.KnowsMinor(before, MajorPartnerSeat) &&
                   !DiplomaticViewerRules.KnowsMinor(before, ViewerSeat),
                "KnowsMinor/KnowsTradePartner must accept met minor and reject unmet minor, major index, and self.");

            // TradeBinding: ImportOffer & BindImportPrices resolve known minor and reject unmet minor
            TradeBinding.BindImportPrices(before);
            assert(before.Diplomacy.TradeNetwork!.ActiveTradeRoutes[0].SetupCostExact == 50m,
                "BindImportPrices must bind SetupCostExact for known minor import route.");
            var unmetRoute = new TradeRouteDetailDto
            {
                OriginEmpireIndex = UnmetMinorSeat, DestinationEmpireIndex = ViewerSeat,
                ResourceType = "Resource12", ResourceName = "Luxury12"
            };
            assert(TradeBinding.ImportOffer(before, unmetRoute) == null,
                "TradeBinding.ImportOffer must reject unmet minor route.");

            // ResourceLedger.Offers sums known minor offers without failing closed on uncontacted minor ExternalTrade == null
            before.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 6, Name = "CitylessMinor", Status = "Active", ExternalTrade = null
            });
            var offers = ResourceLedger.Offers(before, before.Economy.Resources[0]);
            assert(offers.Bought == 0 && offers.Shared == 0 && offers.OpenCapacity == 2,
                $"ResourceLedger.Offers must include known minor open capacity (got Bought={offers.Bought}, Shared={offers.Shared}, Open={offers.OpenCapacity}).");
            var afterOffers = ResourceLedger.Offers(after, after.Economy.Resources[0]);
            assert(afterOffers.Bought == 1 && afterOffers.OpenCapacity == 1,
                $"ResourceLedger.Offers after minor purchase expected Bought=1/Open=1, got {afterOffers}.");

            // EconomyAndTradePanels VisibleTradeLinks / PartnerTradeUpkeep / KnownTradeSubtotal include minor partner
            assert(EnginePanelInspector.PartnerTradeUpkeep(after, KnownMinorSeat) == 6.5f &&
                   EnginePanelInspector.PartnerTradeUpkeep(after, UnmetMinorSeat) == -1f &&
                   EnginePanelInspector.KnownTradeSubtotal(after) == 16.5m,
                $"VisibleTradeLinks must include known minor upkeep (6.5) + major (10) = 16.5 and reject unmet minor.");

            var reconSb = new StringBuilder();
            EnginePanelInspector.AppendEmpireMoneyReconciliation(reconSb, after);
            assert(reconSb.ToString().Contains("E4 Olmecs", StringComparison.Ordinal),
                $"Money reconciliation missing known minor trade link:\n{reconSb}");

            // Panels: TradeNetworkPanel, ResourceDetail, Diplomacy & Minors panels surface minor ExternalTrade
            string tradePanel = EnginePanelInspector.InspectPanel(after, "trade", KnownMinorSeat.ToString());
            assert(tradePanel.Contains("E4 (Olmecs, Independent People)", StringComparison.Ordinal) &&
                   tradePanel.Contains("Resource12", StringComparison.Ordinal) &&
                   tradePanel.Contains("Bought=1", StringComparison.Ordinal),
                $"TradeNetworkPanel missing known minor market:\n{tradePanel}");
            string unmetTradePanel = EnginePanelInspector.InspectPanel(after, "trade", UnmetMinorSeat.ToString());
            assert(unmetTradePanel.Contains("No matching partner in your contacts.", StringComparison.Ordinal) &&
                   !unmetTradePanel.Contains("E5", StringComparison.Ordinal),
                $"TradeNetworkPanel must reject unmet minor targetId:\n{unmetTradePanel}");
            assert(EnginePanelInspector.TryInspectResource(after, "resource:Luxury12", out string resDetail) &&
                   resDetail.Contains("E4 | Purchased=`1`", StringComparison.Ordinal),
                $"ResourceDetail missing known minor supplier:\n{resDetail}");
            string minorsPanel = EnginePanelInspector.InspectPanel(after, "minors", null);
            assert(minorsPanel.Contains("trade_buy(empireId=4", StringComparison.Ordinal) &&
                   minorsPanel.Contains("Resource12", StringComparison.Ordinal),
                $"Minors panel missing minor ExternalTrade summary:\n{minorsPanel}");

            // End-to-end trade_buy pipeline for known minor (single purchase & buy-all category)
            var (errSingle, cmdSingle) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "minor-buy-1", "trade_buy",
                new Dictionary<string, string> { { "empireId", "4" }, { "op", "buy" }, { "resource", "Resource12" }, { "count", "1" } },
                before);
            assert(errSingle == null && cmdSingle != null && cmdSingle.Parameters["otherEmpireIndex"] == "4",
                $"TranslateToBridgeCommand failed for known minor: {errSingle}");
            assert(SimulationOrderToolHandler.ValidateAgainstLiveState(cmdSingle!, before) == null,
                $"ValidateAgainstLiveState rejected valid known-minor trade: {SimulationOrderToolHandler.ValidateAgainstLiveState(cmdSingle!, before)}");
            var ticketSingle = new GameActionResultDto
            {
                ActionId = "minor-buy-1", ActionType = "trade_resource",
                OrderType = "OrderSetTradeResourceAccessCount", Succeeded = true,
                OrderResponse = "Valid", PostOrderResponse = "Valid"
            };
            var diffSingle = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(ViewerSeat, cmdSingle!, ticketSingle, before, after);
            assert(diffSingle.Outcome == OrderOutcomeKind.Applied &&
                   diffSingle.Feedback.Contains("Empire #4", StringComparison.Ordinal) &&
                   diffSingle.Feedback.Contains("Bought=0->1", StringComparison.Ordinal) &&
                   diffSingle.Feedback.Contains("PartnerLinkUpkeep(E4)=0.0 -> -6.5/t", StringComparison.Ordinal),
                $"TradeEvidence failed for known minor purchase: {diffSingle.Outcome} | {diffSingle.Feedback}");

            // Buy-all category for known minor
            var (errCat, cmdCat) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "minor-buy-all", "trade_buy",
                new Dictionary<string, string> { { "empireId", "4" }, { "op", "buy" }, { "category", "Luxury" } },
                before);
            assert(errCat == null && cmdCat != null && SimulationOrderToolHandler.ValidateAgainstLiveState(cmdCat, before) == null,
                $"Buy-all Luxury category failed for known minor: {errCat}");

            // Unmet minor MUST be rejected across translate, validate, and boundary
            var (errUnmet, cmdUnmet) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "minor-unmet", "trade_buy",
                new Dictionary<string, string> { { "empireId", "5" }, { "op", "buy" }, { "resource", "Resource12" }, { "count", "1" } },
                before);
            assert(errUnmet != null && cmdUnmet == null, "TranslateToBridgeCommand must reject unmet minor.");
            var forgedCmd = new GameActionCommandDto
            {
                ActionId = "forged-unmet", ActionType = "trade_resource",
                Parameters = new Dictionary<string, string> { { "otherEmpireIndex", "5" }, { "resourceType", "Resource12" }, { "count", "1" }, { "quote", "deadbeef" } }
            };
            string? valUnmet = SimulationOrderToolHandler.ValidateAgainstLiveState(forgedCmd, before);
            assert(valUnmet != null && valUnmet.Contains("UnknownEmpire", StringComparison.Ordinal),
                $"TradeValidator must reject unmet minor with UnknownEmpire, got: {valUnmet}");

            // Boundary rejects corrupted minor receipt exceeding Foreign cap and rejects minor index < NumberOfMajorEmpires
            var badMinorCap = BuildMinorTradeView(updated: true, minorPurchased: 2);
            badMinorCap.Economy.Resources[0].Receipt!.Foreign = 1;
            assert(!BoundaryAccepts(badMinorCap), "Boundary must reject minor NativeDeliveredAccessCount > Receipt.Foreign.");

            var badMinorIdx = BuildMinorTradeView(updated: true, minorPurchased: 1);
            badMinorIdx.Diplomacy.KnownMinorFactions[0].MinorEmpireIndex = 1; // Major slot masquerading as minor
            assert(!BoundaryAccepts(badMinorIdx), "Boundary must reject minor ExternalTrade with major empire index.");
        });

        run("R18-2: Free Trade (A-07) MoneyCostExact==0 allows purchase when IncreaseTradeFailures==None without TradeBudget error", () =>
        {
            var freeView = BuildMinorTradeView(updated: false, unitPrice: 0m, affordable: 0);
            freeView.Economy.MoneyStock = 0f;
            freeView.Economy.MoneyStockExact = 0m;
            var freeOffer = freeView.Diplomacy.KnownMinorFactions[0].ExternalTrade!.Offers[0];
            freeOffer.AvailableCount = 3;
            freeOffer.PurchasedCount = 1;
            freeOffer.AffordableCount = 0; // Native TradeController.Synchronize sets AffordableCount = 0 when MoneyCost == 0!
            freeOffer.MoneyCostExact = 0m;
            freeOffer.MoneyCost = 0f;
            freeOffer.IncreaseTradeFailures = "None";

            assert(TradeSelection.EffectiveAffordableCount(freeOffer) == 2 &&
                   TradeSelection.CanAdjust(freeOffer, 2) &&
                   TradeSelection.CanAdjust(freeOffer, 3) &&
                   !TradeSelection.CanAdjust(freeOffer, 4),
                "Free trade (MoneyCostExact==0, IncreaseTradeFailures==None) must allow up to AvailableCount - PurchasedCount.");

            var (errBuy, cmdBuy) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "free-1", "trade_buy",
                new Dictionary<string, string> { { "empireId", "4" }, { "op", "buy" }, { "resource", "Resource12" }, { "count", "3" } },
                freeView);
            assert(errBuy == null && cmdBuy != null && SimulationOrderToolHandler.ValidateAgainstLiveState(cmdBuy, freeView) == null,
                $"Free trade must NOT be blocked by TradeBudget: translate={errBuy}, validate={SimulationOrderToolHandler.ValidateAgainstLiveState(cmdBuy!, freeView)}");

            // buyAllAffordable=true also succeeds on free trade!
            var (errMax, cmdMax) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "free-max", "trade_buy",
                new Dictionary<string, string> { { "empireId", "4" }, { "op", "buy" }, { "resource", "Resource12" }, { "buyAllAffordable", "true" } },
                freeView);
            assert(errMax == null && cmdMax != null && cmdMax.Parameters["count"] == "3" &&
                   SimulationOrderToolHandler.ValidateAgainstLiveState(cmdMax, freeView) == null,
                $"Free trade buyAllAffordable=true must resolve count=3: err={errMax}");

            // Negative controls: blocked free trade, paid trade with AffordableCount=0, unknown cost
            freeOffer.IncreaseTradeFailures = "NoPath";
            assert(TradeSelection.EffectiveAffordableCount(freeOffer) == 0 && !TradeSelection.CanAdjust(freeOffer, 2),
                "Blocked free trade (IncreaseTradeFailures != None) must stay blocked.");
            freeOffer.IncreaseTradeFailures = "None";
            freeOffer.MoneyCostExact = 10m;
            assert(TradeSelection.EffectiveAffordableCount(freeOffer) == 0 && !TradeSelection.CanAdjust(freeOffer, 2),
                "Non-free trade with AffordableCount=0 must stay budget-blocked.");
            var (errPaid, cmdPaid) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "paid-0", "trade_buy",
                new Dictionary<string, string> { { "empireId", "4" }, { "op", "buy" }, { "resource", "Resource12" }, { "count", "2" } },
                freeView);
            string? valPaid = cmdPaid != null ? SimulationOrderToolHandler.ValidateAgainstLiveState(cmdPaid, freeView) : errPaid;
            assert(valPaid != null && valPaid.Contains("TradeBudget", StringComparison.Ordinal),
                $"Paid trade with AffordableCount=0 must fail with TradeBudget, got: {valPaid}");
            freeOffer.MoneyCostExact = null;
            assert(TradeSelection.EffectiveAffordableCount(freeOffer) == 0 && !TradeSelection.CanAdjust(freeOffer, 2),
                "Unknown MoneyCostExact must never be treated as free.");
        });

        run("R18-3: Six Trade Receipt & Ledger Edge Cases (A-08a..f) + native DepartmentOfResources PE parity", () =>
        {
            // A-08a: TradeRoadStatus.None explicitly yields 0 delivered when active==0 && frozen==0 && nd==0m
            var noneRoadOffer = new TradedResourceOfferDto
            {
                ResourceName = "Luxury12", ResourceType = "Resource12",
                PurchasedCount = 3, SharedCount = 0, IsSharedExchange = false,
                ExchangeRoadStatus = "None", NativeDeliveredAccessCount = 0m,
                ValidAccesses = new List<TradeResourceSourceDto>(),
                FrozenAccesses = new List<TradeResourceSourceDto>()
            };
            assert(noneRoadOffer.Received() == 0 && EnginePanelInspector.LicenseSourceFlags(noneRoadOffer) == "",
                $"A-08a: TradeRoadStatus.None with empty active/frozen and nd=0 must return Received()==0 with no [DESTROYED] flag.");
            noneRoadOffer.NativeDeliveredAccessCount = 1m;
            assert(!noneRoadOffer.Received().HasValue, "A-08a: Positive nd on None road must fail closed.");
            var noneRoadView = BuildMinorTradeView(updated: true, minorPurchased: 1);
            var noneViewOffer = noneRoadView.Diplomacy.KnownMinorFactions[0].ExternalTrade!.Offers[0];
            noneViewOffer.ExchangeRoadStatus = "None";
            noneViewOffer.ValidAccesses = new List<TradeResourceSourceDto>();
            noneViewOffer.NativeDeliveredAccessCount = 1m;
            assert(!BoundaryAccepts(noneRoadView), "A-08a: PlayerViewBoundary must reject positive NativeDeliveredAccessCount on None road.");

            // A-08b: UnlockedBonusAccess & GameDifficultyAccess attributed instead of Unattributed
            var emptyReceipt = JsonSerializer.Deserialize<ResourceReceiptDto>("{}")!;
            assert(emptyReceipt.UnlockedBonusAccess == null && emptyReceipt.GameDifficultyAccess == null,
                "A-08b: UnlockedBonusAccess & GameDifficultyAccess must default to null.");
            var bonusView = BuildMinorTradeView(updated: false);
            var res = bonusView.Economy.Resources[0];
            res.TotalAccessCount = 5f;
            res.TotalAccessCountExact = 5m;
            res.Receipt = new ResourceReceiptDto
            {
                Cities = 2, Outposts = 0, Foreign = 0, Spy = 0, Leech = 0,
                UnlockedBonusAccess = 2m, GameDifficultyAccess = 1m
            };
            assert(res.Receipt.Fits(5f), "A-08b: ResourceReceiptDto.Fits must accept non-negative UnlockedBonus/GameDifficulty.");
            string receiptText = EnginePanelInspector.ResourceReceiptText(bonusView, res, compact: false);
            assert(receiptText.Contains("UnlockedBonus=`2`", StringComparison.Ordinal) &&
                   receiptText.Contains("GameDifficulty=`1`", StringComparison.Ordinal) &&
                   !receiptText.Contains("Unattributed=", StringComparison.Ordinal),
                $"A-08b: UnlockedBonus & GameDifficulty must be attributed instead of Unattributed: {receiptText}");
            res.Receipt.UnlockedBonusAccess = -1m;
            assert(!res.Receipt.Fits(5f), "A-08b: Negative UnlockedBonusAccess must fail Fits.");

            // PE check on Amplitude.Mercury.Firstpass.dll for A-08b native methods
            string firstpassDll = @".local\HUMANKIND\Humankind_Data\Managed\Amplitude.Mercury.Firstpass.dll";
            assert(HasPeMember(firstpassDll, "Amplitude.Mercury.Simulation.DepartmentOfResources", "GetResourceAccessFromUnlockedBonus", isMethod: true) &&
                   HasPeMember(firstpassDll, "Amplitude.Mercury.Simulation.DepartmentOfResources", "GetResourceAccessFromGameDifficulty", isMethod: true),
                "A-08b: Native DepartmentOfResources bonus/difficulty methods must exist in Amplitude.Mercury.Firstpass.dll.");

            // A-08c: Mixed paid+shared transitions including Suspended & lagging raw SharedCount
            var suspendedMixed = new TradedResourceOfferDto
            {
                ResourceName = "Luxury12", ResourceType = "Resource12",
                PurchasedCount = 2, SharedCount = 3, AvailableCount = 7,
                IsSharedExchange = true, ExchangeRoadStatus = "Suspended",
                NativeDeliveredAccessCount = 0m,
                ValidAccesses = new List<TradeResourceSourceDto>(),
                FrozenAccesses = new List<TradeResourceSourceDto> { new() { Value = 7 } }
            };
            assert(!suspendedMixed.Received().HasValue &&
                   suspendedMixed.SharedDelivery() == new ExchangeDeliveryReading(0, 7, true, false, false),
                "A-08c: Suspended shared exchange with leftover PurchasedCount and lagging raw SharedCount must resolve SharedDelivery(0,7,frozen) without conflating paid.");

            var activeTransition = new TradedResourceOfferDto
            {
                ResourceName = "Luxury12", ResourceType = "Resource12",
                PurchasedCount = 2, SharedCount = 0, AvailableCount = 7,
                IsSharedExchange = true, ExchangeRoadStatus = "Active",
                NativeDeliveredAccessCount = 7m,
                ValidAccesses = new List<TradeResourceSourceDto> { new() { Value = 7 } },
                FrozenAccesses = new List<TradeResourceSourceDto>()
            };
            assert(!activeTransition.Received().HasValue &&
                   activeTransition.SharedDelivery() == new ExchangeDeliveryReading(7, 7, false, false, false),
                "A-08c: Active shared exchange during transition (SharedCount=0, Valid=[7], nd=7) must resolve SharedDelivery(7,7).");
            activeTransition.NativeDeliveredAccessCount = 5m; // Contradicts active breakdown
            assert(!activeTransition.SharedDelivery().HasValue,
                "A-08c: Active shared transition with contradictory NativeDeliveredAccessCount must still fail closed.");

            var destroyedShared = new TradedResourceOfferDto
            {
                ResourceName = "Luxury12", ResourceType = "Resource12",
                PurchasedCount = 0, SharedCount = 4, AvailableCount = 4,
                IsSharedExchange = true, ExchangeRoadStatus = "Destroyed",
                NativeDeliveredAccessCount = 0m,
                ValidAccesses = new List<TradeResourceSourceDto>(),
                FrozenAccesses = new List<TradeResourceSourceDto>()
            };
            assert(destroyedShared.SharedDelivery() == new ExchangeDeliveryReading(0, 4, false, false, false) &&
                   EnginePanelInspector.LicenseSourceFlags(destroyedShared) == " [DESTROYED]",
                "A-08c: Destroyed shared exchange with empty lists & nd=0 must resolve (0,4) [DESTROYED].");

            // A-08d: PartnerLinkUpkeepExact deduplication across multi-resource partner links
            var emptyRoute = JsonSerializer.Deserialize<TradeRouteDetailDto>("{}")!;
            assert(emptyRoute.PartnerLinkUpkeepExact == null, "A-08d: PartnerLinkUpkeepExact must default to null.");
            var multiRoutes = new List<TradeRouteDetailDto>
            {
                new() { OriginEmpireIndex = 2, DestinationEmpireIndex = 0, ResourceType = "Resource01", LinkUpkeepExact = 14.25m, PartnerLinkUpkeepExact = 14.25m },
                new() { OriginEmpireIndex = 2, DestinationEmpireIndex = 0, ResourceType = "Resource02", LinkUpkeepExact = 14.25m, PartnerLinkUpkeepExact = 14.25m },
                new() { OriginEmpireIndex = 2, DestinationEmpireIndex = 0, ResourceType = "Resource03", LinkUpkeepExact = 14.25m, PartnerLinkUpkeepExact = 14.25m },
                new() { OriginEmpireIndex = 4, DestinationEmpireIndex = 0, ResourceType = "Resource12", LinkUpkeepExact = 6.0m, PartnerLinkUpkeepExact = 6.0m },
                new() { OriginEmpireIndex = 4, DestinationEmpireIndex = 0, ResourceType = "Resource13", LinkUpkeepExact = 6.0m, PartnerLinkUpkeepExact = 6.0m },
                new() { OriginEmpireIndex = 0, DestinationEmpireIndex = 2, ResourceType = "Resource05", LinkUpkeepExact = 99m, PartnerLinkUpkeepExact = 99m } // export ignored
            };
            assert(TradeBinding.SumUniquePartnerLinkUpkeep(multiRoutes, viewer: 0) == 20.25m,
                $"A-08d: Partner-level link upkeep must never double-count across rows on the same partner (expected 20.25m, got {TradeBinding.SumUniquePartnerLinkUpkeep(multiRoutes, 0)}).");

            // A-08e: Empty foreign market on current Bridge (0.6.20) with BuyableAccesses == null by design
            var preContact = BuildMinorTradeView(updated: false);
            preContact.Meta.KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = ViewerSeat, IsSelf = true, IsAlive = true }
            };
            preContact.Diplomacy.MajorRelations.Clear();
            preContact.Diplomacy.KnownMinorFactions.Clear();
            preContact.Economy.Resources[0].BuyableAccesses = null;
            assert(EnginePanelInspector.HasObservedEmptyForeignMarket(preContact, preContact.Economy.Resources[0]),
                "A-08e: Pre-contact live 0.6.20 frame with BuyableAccesses==null must be treated as observed empty foreign market.");
            string econPre = EnginePanelInspector.InspectPanel(preContact, "economy", null);
            assert(econPre.Contains("OpenOfferCapacity=`0` (0 observed foreign offers)", StringComparison.Ordinal) &&
                   !econPre.Contains("BoughtFromForeign=`unknown`", StringComparison.Ordinal) &&
                   !econPre.Contains("Shared=`unknown`", StringComparison.Ordinal),
                $"A-08e: Economy panel must display 0 / omit default-zero (not unknown) for observed empty market:\n{econPre}");
            preContact.UnavailableSections.Add("Domain10.Diplomacy");
            assert(!EnginePanelInspector.HasObservedEmptyForeignMarket(preContact, preContact.Economy.Resources[0]),
                "A-08e: Unavailable Domain10.Diplomacy must fail closed.");

            // A-08f: Cancelling last license on zero-supply offer emits TotalAccess, PartnerLinkUpkeep & EmpireTotalTradeUpkeep
            var cancelBefore = BuildMinorTradeView(updated: true, minorPurchased: 2);
            cancelBefore.Meta.SandboxFrame = 500;
            cancelBefore.Economy.Resources[0].TotalAccessCount = 5f;
            cancelBefore.Economy.Resources[0].TotalAccessCountExact = 5m;
            var cancelRow = cancelBefore.Diplomacy.KnownMinorFactions[0].ExternalTrade!.Offers[0];
            cancelRow.AvailableCount = 0;
            cancelRow.AffordableCount = -2;
            cancelRow.ValidAccesses = new List<TradeResourceSourceDto>();
            var cancelAfter = BuildMinorTradeView(updated: false);
            cancelAfter.Meta.SandboxFrame = 501;
            cancelAfter.Economy.Resources[0].TotalAccessCount = 3f;
            cancelAfter.Economy.Resources[0].TotalAccessCountExact = 3m;
            cancelAfter.Diplomacy.KnownMinorFactions[0].ExternalTrade!.Offers.Clear();

            var (cancelErr, cancelCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "cancel-last", "trade_buy",
                new Dictionary<string, string> { { "empireId", "4" }, { "op", "reduce" }, { "resource", "Resource12" }, { "count", "0" } },
                cancelBefore);
            assert(cancelErr == null && cancelCmd != null, $"A-08f cancel translate failed: {cancelErr}");
            var cancelTicket = new GameActionResultDto
            {
                ActionId = "cancel-last", ActionType = "trade_resource",
                OrderType = "OrderSetTradeResourceAccessCount", Succeeded = true,
                OrderResponse = "Valid", PostOrderResponse = "Valid",
                ObservedLicenseChange = new OwnLicenseChangeDto
                {
                    ViewerEmpireIndex = ViewerSeat, OtherEmpireIndex = KnownMinorSeat,
                    GameId = GameId, LoadId = cancelBefore.Meta.LoadId, ActionId = "cancel-last",
                    Turn = cancelBefore.Meta.Turn, ResourceType = "Resource12", ResourceName = "Luxury12",
                    ReviewedQuote = cancelCmd!.Parameters["quote"], PreviousPurchasedCount = 2, PurchasedCount = 0
                }
            };
            var cancelDiff = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(ViewerSeat, cancelCmd, cancelTicket, cancelBefore, cancelAfter);
            assert(cancelDiff.Outcome == OrderOutcomeKind.Applied &&
                   cancelDiff.Feedback.Contains("2 -> 0", StringComparison.Ordinal) &&
                   cancelDiff.Feedback.Contains("TotalAccess=5 -> 3", StringComparison.Ordinal) &&
                   cancelDiff.Feedback.Contains("PartnerLinkUpkeep(E4)=-6.5 -> 0.0/t", StringComparison.Ordinal) &&
                   cancelDiff.Feedback.Contains("EmpireTotalTradeUpkeep=-16.5 -> -10.0/t", StringComparison.Ordinal),
                $"A-08f: Vanishing zero-supply cancel receipt must still emit TotalAccess, PartnerLinkUpkeep, and EmpireTotalTradeUpkeep: {cancelDiff.Feedback}");
        });

        run("R18-4: Military quick wins (InfiltrationGains 3 FIMS fields, MilitaryDiffVerifier no action=ai hint in manual mode, LateWar EntityCache & Military ArmyInfo O(1) index)", () =>
        {
            string root = FindRepoRoot();
            string firstpassDll = @".local\HUMANKIND\Humankind_Data\Managed\Amplitude.Mercury.Firstpass.dll";

            // 1. InfiltrationGainsDto 3 missing FimsInfo fields + PE parity + rendering
            assert(HasPeMember(firstpassDll, "Amplitude.Mercury.Interop.FimsInfo", "Faith", isMethod: false) &&
                   HasPeMember(firstpassDll, "Amplitude.Mercury.Interop.FimsInfo", "PublicOrder", isMethod: false) &&
                   HasPeMember(firstpassDll, "Amplitude.Mercury.Interop.FimsInfo", "StealthDetection", isMethod: false),
                "FimsInfo must expose Faith, PublicOrder, and StealthDetection in Amplitude.Mercury.Firstpass.dll.");
            string combatPropsSrc = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MilitaryAndCombatExtractor.CombatProps.cs")));
            assert(combatPropsSrc.Contains("PublicOrderExact = NativeValue.Exact(fims.PublicOrder)", StringComparison.Ordinal) &&
                   combatPropsSrc.Contains("StealthDetectionExact = NativeValue.Exact(fims.StealthDetection)", StringComparison.Ordinal) &&
                   combatPropsSrc.Contains("FaithExact = NativeValue.Exact(fims.Faith)", StringComparison.Ordinal),
                "MilitaryAndCombatExtractor.CombatProps.cs must map fims.PublicOrder, fims.StealthDetection, and fims.Faith.");
            var infView = BuildMinorTradeView(updated: false);
            infView.Military.ActiveInfiltrations.Add(new ActiveInfiltrationDto
            {
                ArmyGuid = 777, ArmyEmpireIndex = ViewerSeat, TargetEmpireIndex = MajorPartnerSeat,
                TileIndex = 10, Column = 10, Row = 0, InfiltrationType = "ExploitDistrict",
                InfiltrationTurnsRemaining = 0, EffectTurnsRemaining = 5, IsFinished = true, TurnCompleted = 39,
                Gains = new InfiltrationGainsDto { PublicOrderExact = 5m, FaithExact = 3.5m, StealthDetectionExact = 2m }
            });
            string gainsPanel = EnginePanelInspector.FormatRansacksAndInfiltrationsPanel(infView);
            assert(gainsPanel.Contains("Stab=+5", StringComparison.Ordinal) &&
                   gainsPanel.Contains("Faith=+3.5", StringComparison.Ordinal) &&
                   gainsPanel.Contains("Detect=+2", StringComparison.Ordinal),
                $"FormatRansacksAndInfiltrationsPanel must render Stab/Faith/Detect: {gainsPanel}");

            // 2. MilitaryDiffVerifier never emits stale action="ai" hint in manual combat mode
            static EmpireCompleteHumanView BuildManualBattleView(int frame, string state) => new()
            {
                Meta = new TurnMetaAndVictoryState
                {
                    BridgeVersion = ArenaRelease.Current, GameId = GameId, LoadId = "load-mil",
                    SandboxFrame = frame, Turn = 25, EmpireIndex = 0, NumberOfMajorEmpires = 2, IsAlive = true
                },
                Military = new MilitaryCompleteState
                {
                    ActiveBattles = new List<BattleCompleteState>
                    {
                        new()
                        {
                            BattleGuid = 9001, BattleType = "Normal", BattleState = state, IsFinished = false,
                            CurrentRound = 1, MaximumRoundCount = 3,
                            AttackerEmpireIndex = 0, DefenderEmpireIndex = 1,
                            AttackerRetreatFailures = "RetreatLocked", DefenderRetreatFailures = "None",
                            ViewerTurn = new BattleViewerTurnDto
                            {
                                EmpireIndex = 0, BattleState = state, ViewerRole = "Attacker", OwnGroupRole = "Attacker",
                                OwnContenderVerified = true, PlayerControlEnabled = true, RequireManualBattles = true,
                                CanConfirmNow = true, CanRetreatNow = false, CanSetAiControlNow = true
                            }
                        }
                    }
                }
            };
            var bRetreat = BuildManualBattleView(100, "Confirmation");
            var aRetreat = BuildManualBattleView(101, "Confirmation");
            var retreatCmd = new GameActionCommandDto
            {
                ActionId = "ret-1", ActionType = "retreat_battle",
                Parameters = new Dictionary<string, string> { { "battleGuid", "9001" } }
            };
            var retreatTicket = new GameActionResultDto { ActionId = "ret-1", ActionType = "retreat_battle", Succeeded = true, OrderType = "OrderBattleRetreat", OrderResponse = "Valid", PostOrderResponse = "Valid" };
            var retreatRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, retreatCmd, retreatTicket, bRetreat, aRetreat);
            assert(retreatRes.Outcome != OrderOutcomeKind.Applied &&
                   !retreatRes.Feedback.Contains("action=\"ai\"", StringComparison.OrdinalIgnoreCase),
                $"MilitaryDiffVerifier retreat_battle must NEVER emit action=\"ai\" in manual mode: {retreatRes.Feedback}");

            var bAck = BuildManualBattleView(100, "Deployment");
            var aAck = BuildManualBattleView(101, "Deployment");
            var ackCmd = new GameActionCommandDto
            {
                ActionId = "ack-1", ActionType = "acknowledge_battle_result",
                Parameters = new Dictionary<string, string> { { "battleGuid", "9001" } }
            };
            var ackTicket = new GameActionResultDto { ActionId = "ack-1", ActionType = "acknowledge_battle_result", Succeeded = true, OrderType = "OrderBattleResultAcknowledge", OrderResponse = "Valid", PostOrderResponse = "Valid" };
            var ackRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, ackCmd, ackTicket, bAck, aAck);
            assert(ackRes.Outcome != OrderOutcomeKind.Applied &&
                   !ackRes.Feedback.Contains("action=\"ai\"", StringComparison.OrdinalIgnoreCase),
                $"MilitaryDiffVerifier acknowledge_battle_result must NEVER emit action=\"ai\" in manual mode: {ackRes.Feedback}");

            string diffVerSrc = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "MilitaryDiffVerifier.cs")));
            assert(!diffVerSrc.Contains("Resolve combat with `action=\\\"ai\\\"`", StringComparison.Ordinal),
                "MilitaryDiffVerifier.cs must not hardcode stale 'Resolve combat with action=\"ai\"' hints.");

            // 3. LateWarTelemetryExtractor (SandboxFrame, LoadId) EntityMaps cache & zero viewer state
            string lateWarSrc = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "LateWarTelemetryExtractor.cs")));
            string entityCacheSrc = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "LateWarTelemetryExtractor.EntityCache.cs")));
            assert(lateWarSrc.Contains("GetOrBuildLiveEntityMaps(gameSnap.SandboxFrame, SnapshotSyncHook.CurrentRulesLoadId)", StringComparison.Ordinal) &&
                   entityCacheSrc.Contains("cachedEntityMapsFrame == sandboxFrame", StringComparison.Ordinal) &&
                   entityCacheSrc.Contains("string.Equals(cachedEntityMapsLoadId, loadId, StringComparison.Ordinal)", StringComparison.Ordinal) &&
                   entityCacheSrc.Contains("ClearLiveEntityMapsCache()", StringComparison.Ordinal) &&
                   entityCacheSrc.Contains("if (!built.Ready) return built;", StringComparison.Ordinal) &&
                   !entityCacheSrc.Contains("viewer", StringComparison.OrdinalIgnoreCase) &&
                   !entityCacheSrc.Contains("EmpireIndex", StringComparison.Ordinal),
                "LateWarTelemetryExtractor EntityMaps cache must key strictly on (SandboxFrame, LoadId), auto-invalidate, and hold ZERO viewer-specific data.");

            // 4. MilitaryAndCombatExtractor single-pass ArmyInfo O(1) index
            string milSrc = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MilitaryAndCombatExtractor.cs")));
            string armyIndexSrc = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MilitaryAndCombatExtractor.ArmyIndex.cs")));
            assert(milSrc.Contains("using (BeginArmyInfoCaptureScope())", StringComparison.Ordinal) &&
                   milSrc.Contains("idx.TryGetSlot(dto.ArmyGuid, out int slot)", StringComparison.Ordinal) &&
                   armyIndexSrc.Contains("Dictionary<ulong, int>", StringComparison.Ordinal) &&
                   armyIndexSrc.Contains("[ThreadStatic]", StringComparison.Ordinal) &&
                   armyIndexSrc.Contains("l1Pool.Frame == frame0", StringComparison.Ordinal) &&
                   armyIndexSrc.Contains("ai.PoolAllocationIndex != i || ai.SimulationEntityGUID == 0UL", StringComparison.Ordinal),
                "MilitaryAndCombatExtractor must build a single-pass Dictionary<ulong, int> World.ArmyInfo index once per capture with tear-check and O(1) ReadFormationUiFacts lookup.");
        });

        run("R18-5: Strict net472/C# 7.3 compliance, line caps (<= 980), zero LocalEmpire/EffectMapper, and zero unreviewed native constructors across all R18 Eng2 Bridge & BridgeGuard files", () =>
        {
            string root = FindRepoRoot();
            (string RelPath, int MaxLines, int MaxOrderCtors, int MaxRequestCtors)[] checkedFiles =
            {
                ("src/HumankindLLMBridge/SandboxAccess.cs", 980, 0, 0),
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs", 970, 0, 0),
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.MinorTrade.cs", 980, 0, 0),
                ("src/HumankindLLMBridge/ResourceReceipt.cs", 980, 0, 1),
                ("src/HumankindLLMBridge/Extractors/ViewerTradeNetwork.cs", 980, 0, 0),
                ("src/HumankindLLMBridge/Orders/TradeOrders.cs", 980, 2, 0),
                ("src/HumankindLLMBridge/Orders/OwnLicenseObserver.cs", 980, 0, 0),
                ("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.CombatProps.cs", 980, 0, 0),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs", 800, 0, 0),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.EntityCache.cs", 980, 0, 0),
                ("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs", 970, 0, 0),
                ("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.ArmyIndex.cs", 980, 0, 0),
                ("src/PlayerScope/BridgeGuard/DiplomaticViewerRules.cs", 980, 0, 0),
                ("src/PlayerScope/BridgeGuard/TradeBinding.cs", 980, 0, 0),
                ("src/PlayerScope/BridgeGuard/ProgressionAndSocietyModels.cs", 980, 0, 0)
            };

            string forbiddenLocal = "Local" + "Empire";
            string forbiddenEffectMapper = "Effect" + "Mapper";

            foreach (var (relPath, maxLines, maxOrders, maxRequests) in checkedFiles)
            {
                string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                assert(File.Exists(full), $"Expected R18 file missing: {relPath}");
                string raw = File.ReadAllText(full);
                int lines = File.ReadAllLines(full).Length;
                assert(lines > 0 && lines <= maxLines && lines <= 980,
                    $"{relPath} has {lines} lines (cap <= {maxLines}).");

                string code = StripCSharpComments(raw);
                assert(!code.Contains(forbiddenLocal, StringComparison.OrdinalIgnoreCase) &&
                       !code.Contains(forbiddenEffectMapper, StringComparison.Ordinal),
                    $"{relPath} contains forbidden {forbiddenLocal} or {forbiddenEffectMapper} reference.");

                assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\bnew\(\)") &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{") &&
                       !code.Contains("^1", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[\w.]+\s*;"),
                    $"{relPath} violated net472 / C# 7.3 syntax rules.");

                int orderCtors = Regex.Matches(code, @"\bnew\s+Order\w*").Count;
                int requestCtors = Regex.Matches(code, @"\bnew\s+Request\w*").Count;
                assert(orderCtors <= maxOrders && requestCtors <= maxRequests,
                    $"{relPath} introduced unexpected native constructors (orders={orderCtors}/{maxOrders}, requests={requestCtors}/{maxRequests}).");
            }

            // Verify MinorTrade bridge wiring & TradeOrders minor contact check
            string minorTradeSrc = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyAndMinorExtractor.MinorTrade.cs")));
            string tradeOrdersSrc = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "TradeOrders.cs")));
            string receiptSrc = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "ResourceReceipt.cs")));
            assert(minorTradeSrc.Contains("minor.MajorEmpireMet & me.EmpireBits", StringComparison.Ordinal) &&
                   minorTradeSrc.Contains("TradeBinding.TryPartner(", StringComparison.Ordinal) &&
                   minorTradeSrc.Contains("ReadVisibleTrade(me, et, true)", StringComparison.Ordinal) &&
                   minorTradeSrc.Contains("TradeBinding.BindImportPrices(view)", StringComparison.Ordinal),
                "DiplomacyAndMinorExtractor.MinorTrade.cs missing required contact/FoW/price-binding guards.");
            assert(tradeOrdersSrc.Contains("TradeBinding.TryGetKnownTradePartner", StringComparison.Ordinal) &&
                   tradeOrdersSrc.Contains("minor.MajorEmpireMet & me.EmpireBits", StringComparison.Ordinal),
                "TradeOrders.cs must validate met minors in both snapshot lookup and live CurrentTrade check.");
            assert(receiptSrc.Contains("GetResourceAccessFromUnlockedBonus", StringComparison.Ordinal) &&
                   receiptSrc.Contains("GetResourceAccessFromGameDifficulty", StringComparison.Ordinal) &&
                   receiptSrc.Contains("ResolvePartnerSharedDescriptor", StringComparison.Ordinal) &&
                   receiptSrc.Contains("DiplomaticViewerRules.KnowsMinor", StringComparison.Ordinal),
                "ResourceReceipt.cs missing bonus/difficulty reflection, sticky shared resolver, or minor receipt support.");
        });
    }
}
