using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static class TradeDelivery20Tests
{
    private const int ViewerSeat = 0;
    private const int PartnerSeat = 2;
    private const int SecondPartnerSeat = 3;
    private const string GameId = "trade-delivery-20";

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(typeof(TradeDelivery20Tests).Assembly.Location) ?? string.Empty })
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
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static EmpireCompleteHumanView BuildTradeView(TradedResourceOfferDto offer, string roadStatus = "Active", int foreignReceipt = 7)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = ArenaRelease.Current,
                GameId = GameId,
                LoadId = "load-trade-20",
                SandboxFrame = 770,
                Turn = 77,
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
                    new() { EmpireIndex = ViewerSeat, IsSelf = true, EmpireName = "Babylonians", IsAlive = true, EraIndex = 2 },
                    new() { EmpireIndex = PartnerSeat, IsSelf = false, EmpireName = "Nubians", IsAlive = true, EraIndex = 2 },
                    new() { EmpireIndex = SecondPartnerSeat, IsSelf = false, EmpireName = "Egyptians", IsAlive = true, EraIndex = 2 }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 2,
                CurrentFactionName = "Civilization_Era2_Carthage",
                CurrentFactionLocalizedName = "Carthaginians"
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 500f,
                MoneyStockExact = 500m,
                InfluenceStock = 200f,
                InfluenceStockExact = 200m,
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
                        TotalAccessCount = foreignReceipt,
                        TotalAccessCountExact = foreignReceipt,
                        Receipt = new ResourceReceiptDto { Foreign = foreignReceipt }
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
                        OtherEmpireIndex = PartnerSeat,
                        OtherEmpireName = "Nubians",
                        OtherIsAlive = true,
                        IsFullyKnown = true,
                        DiplomaticState = "Alliance",
                        ExternalTrade = new TradePartnerStateDto
                        {
                            RoadStatus = roadStatus,
                            TradeFailureFlags = offer.IsSharedExchange == true ? "CannotChangeSharedResource" : "None",
                            HasSharedResourcesDescriptor = offer.IsSharedExchange,
                            CurrentUpkeep = 0f,
                            CurrentUpkeepExact = 0m,
                            Offers = new List<TradedResourceOfferDto> { offer }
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
            PlayerViewBoundary.Check(view, ViewerSeat, GameId, view.Meta.Turn);
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    internal static void Run(Action<bool, string> assert)
    {
        Run((_, test) => test(), assert);
    }

    internal static void Run(Action<string, Action> run)
    {
        static void DefaultAssert(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException(msg);
        }
        Run(run, DefaultAssert);
    }

    private static void Run(Action<string, Action> run, Action<bool, string> assert)
    {
        run("TradeDelivery20-1: Paid licenses validate NativeDeliveredAccessCount, fail closed on mismatch, and preserve Destroyed zero", () =>
        {
            var paid = new TradedResourceOfferDto
            {
                ResourceName = "Luxury12",
                ResourceType = "Resource12",
                PurchasedCount = 5,
                SharedCount = 0,
                IsSharedExchange = false,
                ExchangeRoadStatus = "Active",
                NativeDeliveredAccessCount = 3m,
                ValidAccesses = new List<TradeResourceSourceDto> { new() { Value = 5, ShortSupply = 1, LeechedResources = 1 } },
                FrozenAccesses = new List<TradeResourceSourceDto>()
            };
            assert(paid.Received() == 3 && !paid.SharedDelivery().HasValue,
                "Active paid license with matching NativeDeliveredAccessCount must return 3.");
            assert(EnginePanelInspector.DeliveryText(null, paid).Contains("delivering `3/5` copies (native)", StringComparison.Ordinal) &&
                   EnginePanelInspector.LicenseSourceFlags(paid) == " [SHORT SUPPLY] [LEECHED]",
                "Active paid license delivery text/flags mismatch.");

            // Contradictory native delivery fails closed to null.
            paid.NativeDeliveredAccessCount = 4m;
            assert(!paid.Received().HasValue, "Contradictory NativeDeliveredAccessCount must fail closed to null.");

            // Fractional native delivery fails closed to null.
            paid.NativeDeliveredAccessCount = 2.5m;
            assert(!paid.Received().HasValue, "Fractional NativeDeliveredAccessCount must fail closed to null.");

            // Destroyed road with empty active/frozen lists and NativeDeliveredAccessCount == 0 -> Received() == 0.
            var destroyed = new TradedResourceOfferDto
            {
                ResourceName = "Luxury12",
                ResourceType = "Resource12",
                PurchasedCount = 4,
                SharedCount = 0,
                IsSharedExchange = false,
                ExchangeRoadStatus = "Destroyed",
                NativeDeliveredAccessCount = 0m,
                ValidAccesses = new List<TradeResourceSourceDto>(),
                FrozenAccesses = new List<TradeResourceSourceDto>()
            };
            assert(destroyed.Received() == 0 && EnginePanelInspector.LicenseSourceFlags(destroyed) == " [DESTROYED]",
                "Destroyed road paid license with NativeDeliveredAccessCount=0 and empty lists must return 0.");

            destroyed.NativeDeliveredAccessCount = 1m;
            assert(!destroyed.Received().HasValue, "Destroyed road paid license with positive native delivery must fail closed.");
        });

        run("TradeDelivery20-2: Active shared exchange surfaces 7/7 across SharedDelivery, panels, ResourceDetail, and PromptCompaction", () =>
        {
            var offer = new TradedResourceOfferDto
            {
                ResourceName = "Luxury12",
                ResourceType = "Resource12",
                LocalizedName = "Sage",
                PurchasedCount = 0,
                SharedCount = 7,
                AvailableCount = 7,
                AffordableCount = 0,
                IsSharedExchange = true,
                ExchangeRoadStatus = "Active",
                NativeDeliveredAccessCount = 7m,
                ValidAccesses = new List<TradeResourceSourceDto> { new() { Value = 7 } },
                FrozenAccesses = new List<TradeResourceSourceDto>(),
                IncreaseTradeFailures = "CannotChangeSharedResource",
                DecreaseTradeFailures = "CannotChangeSharedResource"
            };
            var reading = offer.SharedDelivery();
            assert(reading == new ExchangeDeliveryReading(7, 7, false, false, false) && !offer.Received().HasValue,
                $"Expected active SharedDelivery (7,7,false,false,false), got {reading}.");

            var view = BuildTradeView(offer, roadStatus: "Active", foreignReceipt: 7);
            view.Diplomacy.TradeNetwork = new ViewerTradeNetworkDto
            {
                ViewerEmpireIndex = ViewerSeat,
                ActiveTradeRoutes = new List<TradeRouteDetailDto>
                {
                    new()
                    {
                        OriginEmpireIndex = PartnerSeat,
                        DestinationEmpireIndex = ViewerSeat,
                        DepositOwnerIndex = PartnerSeat,
                        ResourceType = "Resource12",
                        ResourceName = "Luxury12",
                        TradedAccessCount = 0,
                        DeliveredAccessCount = 7m,
                        TradeRoadStatus = "Active",
                        IsSharedResource = true
                    }
                }
            };
            assert(BoundaryAccepts(view), "Valid active shared exchange view must pass PlayerViewBoundary.");

            string delivery = EnginePanelInspector.DeliveryText(view, offer);
            assert(delivery.Contains("delivering `7/7` shared copies (native)", StringComparison.Ordinal) &&
                   EnginePanelInspector.LicenseSourceFlags(offer) == "",
                $"Active shared DeliveryText mismatch: {delivery}");

            string tradePanel = EnginePanelInspector.InspectPanel(view, "trade", "2");
            assert(tradePanel.Contains("Shared=True", StringComparison.Ordinal) &&
                   tradePanel.Contains("delivering `7/7` shared copies (native)", StringComparison.Ordinal),
                $"TradeNetworkPanel missing active shared delivery:\n{tradePanel}");

            string dipPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            assert(dipPanel.Contains("Shared Resource Exchanges", StringComparison.Ordinal) &&
                   dipPanel.Contains("`7/7`", StringComparison.Ordinal) &&
                   dipPanel.Contains("delivering `7/7` shared copies (native)", StringComparison.Ordinal),
                $"DiplomacyPanel missing active shared delivery:\n{dipPanel}");

            assert(EnginePanelInspector.TryInspectResource(view, "resource:Luxury12", out string resDetail) &&
                   resDetail.Contains("delivering `7/7` shared copies (native)", StringComparison.Ordinal),
                $"ResourceDetail missing active shared delivery:\n{resDetail}");

            var manuals = new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"));
            var (fullPrompt, _) = TurnPromptAssembler.Assemble(view, manuals, matchMaxTurns: 600);
            assert(fullPrompt.Contains("Shared=7/7", StringComparison.Ordinal),
                $"Full prompt missing Shared=7/7:\n{fullPrompt}");

            // Compact prompt path (> 12 offers).
            var offers = view.Diplomacy.MajorRelations[0].ExternalTrade!.Offers;
            for (int i = 1; i <= 13; i++)
                offers.Add(new TradedResourceOfferDto { ResourceName = $"Luxury{i:00}", ResourceType = $"Resource{i:00}", AvailableCount = 1 });
            var (compactPrompt, _) = TurnPromptAssembler.Assemble(view, manuals, matchMaxTurns: 600);
            assert(compactPrompt.Contains("Shared=7/7", StringComparison.Ordinal),
                $"Compact prompt dropped active shared exchange:\n{compactPrompt}");
        });

        run("TradeDelivery20-3: Frozen shared exchange (SharedCount=7 and SharedCount=0) surfaces 0/7 [FROZEN] without suggesting trade_buy reduce", () =>
        {
            foreach (int sharedCount in new[] { 7, 0 })
            {
                var offer = new TradedResourceOfferDto
                {
                    ResourceName = "Luxury12",
                    ResourceType = "Resource12",
                    LocalizedName = "Sage",
                    PurchasedCount = 0,
                    SharedCount = sharedCount,
                    AvailableCount = 7,
                    AffordableCount = 0,
                    IsSharedExchange = true,
                    ExchangeRoadStatus = "Suspended",
                    NativeDeliveredAccessCount = 0m,
                    ValidAccesses = new List<TradeResourceSourceDto>(),
                    FrozenAccesses = new List<TradeResourceSourceDto> { new() { Value = 7 } },
                    IncreaseTradeFailures = "CannotChangeSharedResource",
                    DecreaseTradeFailures = "CannotChangeSharedResource"
                };
                var reading = offer.SharedDelivery();
                assert(reading == new ExchangeDeliveryReading(0, 7, true, false, false) && !offer.Received().HasValue,
                    $"Frozen shared exchange (SharedCount={sharedCount}) expected (0,7,true,false,false), got {reading}.");
                assert(EnginePanelInspector.LicenseSourceFlags(offer) == " [FROZEN]",
                    $"Frozen shared exchange (SharedCount={sharedCount}) missing [FROZEN] flag.");

                var view = BuildTradeView(offer, roadStatus: "Suspended", foreignReceipt: 0);
                assert(BoundaryAccepts(view), $"Valid frozen shared exchange (SharedCount={sharedCount}) rejected by boundary.");

                string tradePanel = EnginePanelInspector.InspectPanel(view, "trade", "2");
                string dipPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
                string econPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
                assert(tradePanel.Contains("0/7", StringComparison.Ordinal) && tradePanel.Contains("[FROZEN]", StringComparison.Ordinal),
                    $"Trade panel missing 0/7 [FROZEN] (SharedCount={sharedCount}):\n{tradePanel}");
                assert(dipPanel.Contains("0/7", StringComparison.Ordinal) && dipPanel.Contains("[FROZEN]", StringComparison.Ordinal),
                    $"Diplomacy panel missing 0/7 [FROZEN] (SharedCount={sharedCount}):\n{dipPanel}");
                assert(econPanel.Contains("0/7", StringComparison.Ordinal) &&
                       econPanel.Contains("(shared)", StringComparison.Ordinal) &&
                       econPanel.Contains("[FROZEN]", StringComparison.Ordinal) &&
                       !econPanel.Contains("trade_buy", StringComparison.Ordinal) &&
                       !econPanel.Contains("op=\"reduce\"", StringComparison.Ordinal),
                    $"Economy summary must label frozen shared exchange as (shared) [FROZEN] and NEVER suggest trade_buy reduce:\n{econPanel}");

                assert(EnginePanelInspector.TryInspectResource(view, "resource:Luxury12", out string resDetail) &&
                       resDetail.Contains("0/7", StringComparison.Ordinal) &&
                       resDetail.Contains("[FROZEN]", StringComparison.Ordinal),
                    $"ResourceDetail missing frozen shared 0/7 [FROZEN] (SharedCount={sharedCount}):\n{resDetail}");

                var manuals = new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"));
                var (prompt, _) = TurnPromptAssembler.Assemble(view, manuals, matchMaxTurns: 600);
                assert(prompt.Contains("Shared=0/7 [FROZEN]", StringComparison.Ordinal),
                    $"Prompt missing Shared=0/7 [FROZEN] (SharedCount={sharedCount}):\n{prompt}");
            }
        });

        run("TradeDelivery20-4: Mixed paid+shared respects IsSharedExchange=true while legacy IsSharedExchange=null stays fail-closed", () =>
        {
            var nativeShared = new TradedResourceOfferDto
            {
                ResourceName = "Luxury12",
                ResourceType = "Resource12",
                PurchasedCount = 2,
                SharedCount = 7,
                IsSharedExchange = true,
                ExchangeRoadStatus = "Active",
                NativeDeliveredAccessCount = 7m,
                ValidAccesses = new List<TradeResourceSourceDto> { new() { Value = 7 } },
                FrozenAccesses = new List<TradeResourceSourceDto>()
            };
            assert(!nativeShared.Received().HasValue &&
                   nativeShared.SharedDelivery() == new ExchangeDeliveryReading(7, 7, false, false, false),
                "With IsSharedExchange=true, native shared replaces bought and reads via SharedDelivery.");

            var legacyMixed = new TradedResourceOfferDto
            {
                ResourceName = "Luxury12",
                ResourceType = "Resource12",
                PurchasedCount = 2,
                SharedCount = 1,
                IsSharedExchange = null,
                ValidAccesses = new List<TradeResourceSourceDto>(),
                FrozenAccesses = new List<TradeResourceSourceDto> { new() { Value = 2 } }
            };
            var legacyMixedView = BuildTradeView(legacyMixed, roadStatus: "Suspended", foreignReceipt: 0);
            string legacyDelivery = EnginePanelInspector.DeliveryText(legacyMixedView, legacyMixed);
            string legacyTradePanel = EnginePanelInspector.InspectPanel(legacyMixedView, "trade", "2");
            assert(!legacyMixed.Received().HasValue && !legacyMixed.SharedDelivery().HasValue &&
                   EnginePanelInspector.LicenseSourceFlags(legacyMixed) == "" &&
                   legacyDelivery.Contains("received copies unknown", StringComparison.Ordinal) &&
                   !legacyDelivery.Contains("[FROZEN]", StringComparison.Ordinal) &&
                   legacyTradePanel.Contains("received copies unknown", StringComparison.Ordinal) &&
                   !legacyTradePanel.Contains("[FROZEN]", StringComparison.Ordinal),
                $"Legacy mixed paid+shared with IsSharedExchange=null must stay fail-closed with no [FROZEN]: {legacyDelivery}");
        });

        run("TradeDelivery20-5: PlayerViewBoundary rejects duplicate suppliers/offers, invalid road delivery, foreign sum excess, unknown partner, and non-shared SharedCount", () =>
        {
            static EmpireCompleteHumanView CleanPaid() => BuildTradeView(new TradedResourceOfferDto
            {
                ResourceName = "Luxury12",
                ResourceType = "Resource12",
                PurchasedCount = 3,
                SharedCount = 0,
                IsSharedExchange = false,
                ExchangeRoadStatus = "Active",
                NativeDeliveredAccessCount = 3m,
                ValidAccesses = new List<TradeResourceSourceDto> { new() { Value = 3 } },
                FrozenAccesses = new List<TradeResourceSourceDto>()
            }, roadStatus: "Active", foreignReceipt: 3);

            assert(BoundaryAccepts(CleanPaid()), "Baseline valid paid delivery view must pass PlayerViewBoundary.");

            // (a) Duplicate supplier OtherEmpireIndex
            var dupPeer = CleanPaid();
            dupPeer.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = PartnerSeat,
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "Peace",
                ExternalTrade = new TradePartnerStateDto { RoadStatus = "Active" }
            });
            assert(!BoundaryAccepts(dupPeer), "Duplicate supplier OtherEmpireIndex must be rejected.");

            // (b) Duplicate (ResourceName, ResourceType) offer within same peer
            var dupOffer = CleanPaid();
            dupOffer.Diplomacy.MajorRelations[0].ExternalTrade!.Offers.Add(new TradedResourceOfferDto
            {
                ResourceName = "Luxury12",
                ResourceType = "Resource12",
                PurchasedCount = 1
            });
            assert(!BoundaryAccepts(dupOffer), "Duplicate (ResourceName, ResourceType) offer must be rejected.");

            // (c) NativeDeliveredAccessCount > 0 on Suspended or Destroyed road
            foreach (string road in new[] { "Suspended", "Destroyed" })
            {
                var badRoad = CleanPaid();
                var o = badRoad.Diplomacy.MajorRelations[0].ExternalTrade!.Offers[0];
                o.ExchangeRoadStatus = road;
                o.NativeDeliveredAccessCount = 1m;
                assert(!BoundaryAccepts(badRoad), $"NativeDeliveredAccessCount > 0 on {road} road must be rejected.");
            }

            // (d) NativeDeliveredAccessCount > 0 when only FrozenAccesses are present
            var badFrozen = CleanPaid();
            var fo = badFrozen.Diplomacy.MajorRelations[0].ExternalTrade!.Offers[0];
            fo.ValidAccesses = new List<TradeResourceSourceDto>();
            fo.FrozenAccesses = new List<TradeResourceSourceDto> { new() { Value = 3 } };
            fo.NativeDeliveredAccessCount = 1m;
            assert(!BoundaryAccepts(badFrozen), "NativeDeliveredAccessCount > 0 on frozen-only offer must be rejected.");

            // (e) Sum of NativeDeliveredAccessCount across known major partners > receipt.Foreign
            var sumExceed = CleanPaid();
            sumExceed.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = SecondPartnerSeat,
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "Peace",
                ExternalTrade = new TradePartnerStateDto
                {
                    RoadStatus = "Active",
                    HasSharedResourcesDescriptor = false,
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new()
                        {
                            ResourceName = "Luxury12",
                            ResourceType = "Resource12",
                            PurchasedCount = 1,
                            IsSharedExchange = false,
                            ExchangeRoadStatus = "Active",
                            NativeDeliveredAccessCount = 1m,
                            ValidAccesses = new List<TradeResourceSourceDto> { new() { Value = 1 } },
                            FrozenAccesses = new List<TradeResourceSourceDto>()
                        }
                    }
                }
            });
            assert(!BoundaryAccepts(sumExceed), "Sum of major NativeDeliveredAccessCount > receipt.Foreign must be rejected.");

            // (f) NativeDeliveredAccessCount on unknown partner
            var unknownPeer = CleanPaid();
            unknownPeer.Diplomacy.MajorRelations[0].OtherEmpireIndex = 1; // E1 not in KnownFameStandings
            assert(!BoundaryAccepts(unknownPeer), "NativeDeliveredAccessCount on unknown partner must be rejected.");

            // (g) IsSharedExchange == false && SharedCount > 0
            var badShared = CleanPaid();
            badShared.Diplomacy.MajorRelations[0].ExternalTrade!.Offers[0].SharedCount = 2;
            assert(!BoundaryAccepts(badShared), "IsSharedExchange == false with SharedCount > 0 must be rejected.");

            // (h) Legacy ReceivedCount.HasValue rejected alongside native delivery fields
            var legacyCollision = CleanPaid();
            legacyCollision.Diplomacy.MajorRelations[0].ExternalTrade!.Offers[0].ReceivedCount = 3;
            assert(!BoundaryAccepts(legacyCollision), "Legacy ReceivedCount combined with native delivery fields must be rejected.");
        });

        run("TradeDelivery20-6: DTO defaults/round-trip, reflection bindings, and source safety guards on ResourceReceipt.cs & ViewerTradeNetwork.cs", () =>
        {
            var emptyOffer = JsonSerializer.Deserialize<TradedResourceOfferDto>("{}")!;
            assert(emptyOffer.NativeDeliveredAccessCount == null &&
                   emptyOffer.IsSharedExchange == null &&
                   emptyOffer.ExchangeRoadStatus == null &&
                   emptyOffer.ReceivedCount == null,
                "New TradedResourceOfferDto fields must default to null.");
            var emptyPartner = JsonSerializer.Deserialize<TradePartnerStateDto>("{}")!;
            assert(emptyPartner.HasSharedResourcesDescriptor == null,
                "TradePartnerStateDto.HasSharedResourcesDescriptor must default to null.");
            var emptyRoute = JsonSerializer.Deserialize<TradeRouteDetailDto>("{}")!;
            assert(emptyRoute.IsSharedResource == null,
                "TradeRouteDetailDto.IsSharedResource must default to null.");

            string root = FindRepoRoot();
            string receiptSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "ResourceReceipt.cs"));
            string networkSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "ViewerTradeNetwork.cs"));

            string forbiddenLocal = "Local" + "Empire";
            string forbiddenLeech = "Leeching" + "EmpireIndex";
            string forbiddenReceived = ".Received" + "Count =";

            assert(receiptSrc.Contains("DiplomaticViewerRules.KnowsMajor", StringComparison.Ordinal) &&
                   receiptSrc.Contains("view.Settlements.Exists", StringComparison.Ordinal) &&
                   receiptSrc.Contains("ViewerTradeNetwork.TryReadViewerExchangeDelivery", StringComparison.Ordinal) &&
                   !receiptSrc.Contains(forbiddenLocal, StringComparison.OrdinalIgnoreCase) &&
                   !receiptSrc.Contains(forbiddenLeech, StringComparison.Ordinal) &&
                   !receiptSrc.Contains(forbiddenReceived, StringComparison.Ordinal) &&
                   Regex.Matches(receiptSrc, @"\bnew\s+Request\w*").Count == 1,
                "ResourceReceipt.cs failed seat-safety, forbidden-substring, or request-count guards.");

            assert(networkSrc.Contains("MiGetExternalTradeRelation", StringComparison.Ordinal) &&
                   networkSrc.Contains("GetExternalTradeRelation", StringComparison.Ordinal) &&
                   networkSrc.Contains("MiGetExternalTradeExchange", StringComparison.Ordinal) &&
                   networkSrc.Contains("GetExternalTradeExchange", StringComparison.Ordinal) &&
                   networkSrc.Contains("FiSharedResourceDescriptor", StringComparison.Ordinal) &&
                   networkSrc.Contains("SharedResourceDescriptor", StringComparison.Ordinal) &&
                   networkSrc.Contains("MiContainsDescriptor", StringComparison.Ordinal) &&
                   networkSrc.Contains("ContainsDescriptor", StringComparison.Ordinal) &&
                   networkSrc.Contains("TryReadViewerExchangeDelivery", StringComparison.Ordinal) &&
                   networkSrc.Contains("IsSharedResource = isSharedResource", StringComparison.Ordinal) &&
                   !networkSrc.Contains(forbiddenLocal, StringComparison.OrdinalIgnoreCase),
                "ViewerTradeNetwork.cs missing required cached reflection bindings or contains forbidden seat reads.");
        });
    }
}
