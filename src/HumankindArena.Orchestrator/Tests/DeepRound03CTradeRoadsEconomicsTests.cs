using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunDeepRound03CTradeRoadsEconomicsTests(Action<string, Action> Run)
    {
        Run("Round03C-1: TradeRouteDetailDto defaults, JSON round-trip, and ViewerTradeNetwork.cs L1 seat & FoW contract", () =>
        {
            var empty = JsonSerializer.Deserialize<TradeRouteDetailDto>("{}")!;
            Assert(empty.OriginEmpireIndex == -1 &&
                   empty.DestinationEmpireIndex == -1 &&
                   empty.DepositOwnerIndex == -1 &&
                   empty.ResourceType == null &&
                   empty.ResourceName == null &&
                   empty.TradedAccessCount == null &&
                   empty.DeliveredAccessCount == null &&
                   empty.SellerGainExact == null &&
                   empty.SetupCostExact == null &&
                   empty.LinkUpkeepExact == null &&
                   empty.IsForwardTrade == null &&
                   empty.TradeRoadStatus == null &&
                   empty.TradeRoadFlags == null &&
                   empty.IsLeeched == null &&
                   empty.IsPathIntercepted == null &&
                   empty.IsShortSupplied == null &&
                   empty.UnexploredTransitHopsCount == null &&
                   empty.ExploredTransitTerritoryIndices is { Count: 0 },
                "TradeRouteDetailDto defaults must distinguish unknown/unobserved (null/-1) from zero or false.");

            var zeroObserved = new TradeRouteDetailDto
            {
                OriginEmpireIndex = 1,
                DestinationEmpireIndex = 2,
                DepositOwnerIndex = 1,
                ResourceType = "Resource12",
                ResourceName = "Luxury12",
                TradedAccessCount = 1,
                DeliveredAccessCount = 0m,
                SellerGainExact = 0m,
                SetupCostExact = 0m,
                LinkUpkeepExact = 0m,
                IsForwardTrade = false,
                TradeRoadStatus = "Suspended",
                IsLeeched = false,
                IsPathIntercepted = false,
                IsShortSupplied = false,
                ExploredTransitTerritoryIndices = { 0 },
                UnexploredTransitHopsCount = 0
            };
            var roundTripped = JsonSerializer.Deserialize<TradeRouteDetailDto>(JsonSerializer.Serialize(zeroObserved))!;
            Assert(roundTripped.DeliveredAccessCount == 0m &&
                   roundTripped.SellerGainExact == 0m &&
                   roundTripped.SetupCostExact == 0m &&
                   roundTripped.LinkUpkeepExact == 0m &&
                   roundTripped.IsForwardTrade == false &&
                   roundTripped.IsLeeched == false &&
                   roundTripped.IsPathIntercepted == false &&
                   roundTripped.IsShortSupplied == false &&
                   roundTripped.UnexploredTransitHopsCount == 0 &&
                   roundTripped.ExploredTransitTerritoryIndices.SequenceEqual(new[] { 0 }),
                "Genuine zero and false readings on TradeRouteDetailDto must survive JSON serialization.");

            string src = V065Code("src/HumankindLLMBridge/Extractors/ViewerTradeNetwork.cs");
            Assert(!src.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                "ViewerTradeNetwork.cs must never read LocalEmpire.");
            Assert(src.Contains("TradeController", StringComparison.Ordinal) &&
                   src.Contains("ExternalTradeRelations", StringComparison.Ordinal) &&
                   src.Contains("PathAsTerritories", StringComparison.Ordinal) &&
                   src.Contains("TradeLeechRelations", StringComparison.Ordinal) &&
                   !src.Contains("GetSetupTradeBuyerCostPerResource", StringComparison.Ordinal) &&
                   !src.Contains("GetSetupTradeSellerGain", StringComparison.Ordinal) &&
                   !src.Contains("SellerGainExact =",StringComparison.Ordinal) &&
                   !src.Contains("SetupCostExact =",StringComparison.Ordinal) &&
                   src.Contains("TradeBinding.LicenseCount(boughtExact)",StringComparison.Ordinal) &&
                   V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs")
                       .Contains("TradeBinding.BindImportPrices(view)",StringComparison.Ordinal) &&
                   src.Contains("BackwardOnlyTradeRoadAllocator", StringComparison.Ordinal),
                "ViewerTradeNetwork.cs must bind verified L1 TradeController / BaseTradeRelation members.");
            Assert(src.Contains("leftIdx != viewer && rightIdx != viewer", StringComparison.Ordinal) &&
                   src.Contains("buyerIdx != viewer && sellerIdx != viewer", StringComparison.Ordinal) &&
                   src.Contains("DiplomaticViewerRules.KnowsMajor", StringComparison.Ordinal) &&
                   src.Contains("exploredTerritories.Contains", StringComparison.Ordinal) &&
                   src.Contains("!res.HasAppeared || !res.IsDiscovered", StringComparison.Ordinal),
                "ViewerTradeNetwork.cs must enforce viewer-only routes, unmet peer masking, explored-only transit, and resource discovery gating.");
        });

        Run("Economic11: current import terms bind the unique discovered buyer market and preserve a zero price", () =>
        {
            var v=BuildBaseEra1View();
            v.Meta.EmpireIndex=1;
            v.Meta.NumberOfMajorEmpires=4;
            v.Meta.KnownFameStandings=[new() {EmpireIndex=1,IsSelf=true},new() {EmpireIndex=2}];
            var resource=new EmpireResourceStateDto {Name="Luxury12",MapResourceName="Resource12",
                HaveGodAccess=false,IsDiscovered=true,HasAppeared=true};
            v.Economy.Resources=[resource];
            var o=new TradedResourceOfferDto {ResourceName=resource.Name,ResourceType=resource.MapResourceName,
                MoneyCostExact=0m,SharedCount=1,PurchasedCount=0,IncreaseTradeFailures="CannotIncrease"};
            var link=new TradePartnerStateDto { Offers=[o] };
            v.Diplomacy.MajorRelations=[new() {OtherEmpireIndex=2,ExternalTrade=link}];
            var r=new TradeRouteDetailDto {OriginEmpireIndex=2,DestinationEmpireIndex=1,
                ResourceName=resource.Name,ResourceType=resource.MapResourceName};
            v.Diplomacy.TradeNetwork=new() {ViewerEmpireIndex=1,ActiveTradeRoutes=[r]};
            decimal? Price(){TradeBinding.BindImportPrices(v);return r.SetupCostExact;}
            Assert(Price()==0m && !r.SellerGainExact.HasValue && o.IncreaseTradeFailures=="CannotIncrease",
                "Free quote or buyer failure was lost.");
            o.MoneyCostExact=12.0625m;
            Assert(Price()==12.0625m,"A changed native quote did not refresh.");
            resource.IsDiscovered=false;
            Assert(!Price().HasValue,"Undiscovered quote.");
            resource.IsDiscovered=true;
            resource.HaveGodAccess=true;
            Assert(!Price().HasValue,"Privileged quote.");
            resource.HaveGodAccess=false;
            link.Offers.Add(o);
            Assert(!Price().HasValue,"Ambiguous market row.");
            link.Offers.RemoveAt(1);
            o.ResourceName="Luxury01";
            Assert(!Price().HasValue,"Wrong resource name.");
            o.ResourceName=resource.Name;
            v.Diplomacy.TradeNetwork.ViewerEmpireIndex=2;
            Assert(!Price().HasValue,"Foreign ledger.");
            v.Diplomacy.TradeNetwork.ViewerEmpireIndex=1;
            v.Meta.KnownFameStandings.RemoveAt(1);
            Assert(!Price().HasValue,"Unmet seller.");
            v.Meta.KnownFameStandings.Add(new() {EmpireIndex=2});
            r.OriginEmpireIndex=1;
            r.DestinationEmpireIndex=2;
            Assert(!Price().HasValue,"Export leaked buyer price.");
            Assert(TradeBinding.LicenseCount(null)==null && TradeBinding.LicenseCount(0m)==0 &&
                TradeBinding.LicenseCount(2m)==2 && TradeBinding.LicenseCount(1.5m)==null &&
                TradeBinding.LicenseCount(-1m)==null && TradeBinding.LicenseCount((decimal)int.MaxValue+1)==null,
                "Raw, fractional or invalid count converted to a purchased license.");
        });

        Run("Economic11: current trade receipts keep native amounts, viewer, date and one link cost", () =>
        {
            var v=BuildBaseEra1View();
            v.Meta.EmpireIndex=1;
            v.Meta.NumberOfMajorEmpires=4;
            v.Meta.KnownFameStandings=[new() {EmpireIndex=1,IsSelf=true},new() {EmpireIndex=2}];
            v.Meta.BridgeVersion="0.6.19";
            v.Meta.Turn=30;
            v.Economy.Resources=[new() {Name="Luxury12",MapResourceName="Resource12",
                HaveGodAccess=false,HasAppeared=true,IsDiscovered=true}];
            v.Diplomacy.MajorRelations=[new() {OtherEmpireIndex=2,ExternalTrade=new() {
                CurrentUpkeepExact=14.25m,CurrentUpkeep=14.25f,RoadStatus="Active",
                Offers=[new(){ResourceName="Luxury12",ResourceType="Resource12",PurchasedCount=0,SharedCount=1,
                    MoneyCostExact=120m,MoneyCost=120f,IncreaseTradeFailures="CannotIncrease"}]}}];
            v.Diplomacy.TradeNetwork=new() {ViewerEmpireIndex=1,ActiveTradeRoutes=[
                new() {OriginEmpireIndex=1,DestinationEmpireIndex=2,ResourceType="Resource12",ResourceName="Luxury12",
                    SellerGainExact=999m,LinkUpkeepExact=14.25m,DeliveredAccessCount=0m},
                new() {OriginEmpireIndex=2,DestinationEmpireIndex=1,ResourceType="Resource12",ResourceName="Luxury12",
                    SetupCostExact=777m,LinkUpkeepExact=14.25m,TradedAccessCount=8,DeliveredAccessCount=1m}
            ]};
            TurnNotificationDto Notice(int id,int viewer,int peer,decimal gain) => new() {
                NotificationId=id,ViewerEmpireIndex=viewer,ObservedAtTurn=30,FirstSeenTurn=25,IsNewThisTurn=false,
                DataType="ResourceTradedNotificationData",Category="ResourceTraded",PayloadComplete=true,
                Payload=new(){{"BuyerEmpireIndex",peer},{"SellerGain",gain}}
            };
            var foreign=Notice(4,2,2,403m);
            var stale=Notice(5,1,2,404m); stale.ObservedAtTurn=29;
            var partial=Notice(6,1,2,405m); partial.PayloadComplete=false;
            var forged=Notice(7,1,2,406m); forged.Payload["SellerGain"]="406";
            var wrong=Notice(8,1,2,407m); wrong.DataType="Different";
            var ok=Notice(1,1,2,45.0625m);
            var zero=Notice(2,1,2,0m);zero.Turn=24;
            v.EventsAndNotifications.RecentNotifications=[ok,JsonSerializer.Deserialize<TurnNotificationDto>(
                JsonSerializer.Serialize(zero))!,Notice(3,1,3,402m),foreign,stale,partial,forged,wrong,Notice(9,1,2,408m),Notice(9,1,2,409m)];
            string Panel(string? target)=>EnginePanelInspector.InspectPanel(v,"trade",target);
            string p=Panel(null);
            Assert(p.Contains("SellerGain=45.0625 Money | Transaction turn=unknown") &&
                p.Contains("SellerGain=0 Money | Transaction turn=T24") &&
                p.Split("SellerGain=").Length==3 && !p.Contains("999") && !p.Contains("777") &&
                !p.Contains("LinkUpkeep=") && p.Split("14.25/t").Length==2 &&
                p.Contains("Delivered=0") && p.Contains("Delivered=1") && !p.Contains(" x8") &&
                p.Contains("Bought=0 Sold=0 Shared=1") && p.Contains("Buy=CannotIncrease"),
                "Receipt, quote, delivery, shared access or link charge was misattributed.");
            Assert(!Panel("internal").Contains("SellerGain=") && !Panel("3").Contains("SellerGain=") &&
                Panel("2").Contains("SellerGain=45.0625"),"Counterparty filter failed.");
            v.Diplomacy.TradeNetwork=null;
            Assert(Panel(null).Contains("SellerGain=45.0625"),"A historic receipt required a live route.");
        });

        Run("Round03C-2: TradeNetworkPanel renders per-route SellerGainExact, vulnerability warnings, explored transit hops, and client FoW", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 1;
            view.Meta.NumberOfMajorEmpires = 4;
            view.Meta.Turn = 356;
            view.Meta.BridgeVersion = "0.6.17";
            view.Meta.KnownFameStandings =
            [
                new() { EmpireIndex = 1, IsSelf = true },
                new() { EmpireIndex = 2 }
            ];
            view.Map.ExploredTerritories =
            [
                new() { TerritoryIndex = 2, OwnerEmpireIndex = 1 },
                new() { TerritoryIndex = 5, OwnerEmpireIndex = 2 }
            ];
            view.Economy.Resources =
            [
                new() { Name = "Luxury12", MapResourceName = "Resource12", LocalizedName = "Sage", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false },
                new() { Name = "Strategic02", MapResourceName = "Resource41", LocalizedName = "Copper", IsStrategic = true, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false }
            ];
            view.Diplomacy.MajorRelations =
            [
                new()
                {
                    OtherEmpireIndex = 2,
                    OtherEmpireName = "PartnerTwo",
                    ExternalTrade = new TradePartnerStateDto { RoadStatus = "Suspended", TradeFailureFlags = "None" }
                }
            ];
            view.Diplomacy.TradeNetwork = new ViewerTradeNetworkDto
            {
                ViewerEmpireIndex = 1,
                ActiveTradeRoutes =
                {
                    new TradeRouteDetailDto
                    {
                        OriginEmpireIndex = 1, DestinationEmpireIndex = 2, DepositOwnerIndex = 1,
                        ResourceType = "Resource12", ResourceName = "Luxury12",
                        TradedAccessCount = 2, DeliveredAccessCount = 2m,
                        SellerGainExact = 45.5m, TradeRoadStatus = "Active", TradeRoadFlags = "AtLeastLand",
                        IsLeeched = true, ExploredTransitTerritoryIndices = { 2, 5, 99 }, UnexploredTransitHopsCount = 1
                    },
                    new TradeRouteDetailDto
                    {
                        OriginEmpireIndex = 2, DestinationEmpireIndex = 1, DepositOwnerIndex = 2,
                        ResourceType = "Resource41", ResourceName = "Strategic02",
                        TradedAccessCount = 1, DeliveredAccessCount = 0m,
                        SetupCostExact = 120m, LinkUpkeepExact = 14.25m,
                        TradeRoadStatus = "Suspended", IsPathIntercepted = true, IsShortSupplied = true,
                        ExploredTransitTerritoryIndices = { 2 }, UnexploredTransitHopsCount = 0
                    },
                    // Third-party-only route: must be excluded
                    new TradeRouteDetailDto
                    {
                        OriginEmpireIndex = 2, DestinationEmpireIndex = 3, DepositOwnerIndex = 2,
                        ResourceType = "Resource12", ResourceName = "Luxury12", SellerGainExact = 999m, TradeRoadStatus = "Active"
                    },
                    // Unrevealed future resource: must be excluded
                    new TradeRouteDetailDto
                    {
                        OriginEmpireIndex = 1, DestinationEmpireIndex = 2, DepositOwnerIndex = 1,
                        ResourceType = "Resource48", ResourceName = "Strategic08", SellerGainExact = 777m, TradeRoadStatus = "Active"
                    },
                    // Unmet partner: identity must stay masked as Unknown Empire
                    new TradeRouteDetailDto
                    {
                        OriginEmpireIndex = 1, DestinationEmpireIndex = 3, DepositOwnerIndex = 1,
                        ResourceType = "Resource12", ResourceName = "Luxury12", SellerGainExact = 18m, TradeRoadStatus = "Active"
                    }
                }
            };

            string panel = EnginePanelInspector.InspectPanel(view, "trade", null);
            Assert(panel.Contains("### Active trade routes", StringComparison.Ordinal) &&
                   panel.Contains("Route vulnerability alert", StringComparison.Ordinal) &&
                   panel.Contains("Exports -> E2", StringComparison.Ordinal) &&
                   panel.Contains("Imports <- E2", StringComparison.Ordinal) &&
                   panel.Contains("SellerGain=45.5", StringComparison.Ordinal) &&
                   panel.Contains("[LEECHED]", StringComparison.Ordinal) &&
                   panel.Contains("Transit=[Terr#2 -> Terr#5] (+2 unexplored hops)", StringComparison.Ordinal) &&
                   panel.Contains("SetupCost=120", StringComparison.Ordinal) &&
                   panel.Contains("LinkUpkeep=14.25/t", StringComparison.Ordinal) &&
                   panel.Contains("[DISRUPTED:Suspended]", StringComparison.Ordinal) &&
                   panel.Contains("[INTERCEPTED]", StringComparison.Ordinal) &&
                   panel.Contains("[SHORT SUPPLY]", StringComparison.Ordinal) &&
                   panel.Contains("Exports -> Unknown Empire", StringComparison.Ordinal),
                $"TradeNetworkPanel missing expected per-route economics/warnings/transit output:\n{panel}");

            Assert(!panel.Contains("Terr#99", StringComparison.Ordinal) &&
                   !panel.Contains("999", StringComparison.Ordinal) &&
                   !panel.Contains("Strategic08", StringComparison.Ordinal) &&
                   !panel.Contains("Resource48", StringComparison.Ordinal) &&
                   !panel.Contains("E3", StringComparison.Ordinal),
                $"TradeNetworkPanel leaked third-party, unrevealed resource, unmet peer, or unexplored territory:\n{panel}");

            string partnerOnly = EnginePanelInspector.InspectPanel(view, "trade", "2");
            Assert(partnerOnly.Contains("Exports -> E2", StringComparison.Ordinal) &&
                   partnerOnly.Contains("Imports <- E2", StringComparison.Ordinal) &&
                   !partnerOnly.Contains("Unknown Empire", StringComparison.Ordinal),
                $"Partner-filtered trade panel mismatch:\n{partnerOnly}");

            string internalOnly = EnginePanelInspector.InspectPanel(view, "trade", "internal");
            Assert(!internalOnly.Contains("### Active trade routes", StringComparison.Ordinal),
                $"Internal trade panel must omit external active trade routes:\n{internalOnly}");
        });

        Run("Round03C-3: NativeSupremacyRequiredCount, BuyableAccesses contract, WondrousTechnologyKnown rendering & CapitalSettlement cityId consistency", () =>
        {
            string tooltipSrc = V065Code("src/HumankindLLMBridge/SandboxTooltipEvaluators.cs");
            Assert(tooltipSrc.Contains("CheckResourceSupremacyPrerequisite", StringComparison.Ordinal) &&
                   tooltipSrc.Contains("FillResourceAccessInfoFor", StringComparison.Ordinal) &&
                   tooltipSrc.Contains("SupremacyConstructionMinimum", StringComparison.Ordinal) &&
                   !tooltipSrc.Contains("ComputeSupremacyRequiredCount", StringComparison.Ordinal) &&
                   !tooltipSrc.Contains("Ceiling(", StringComparison.Ordinal),
                "Resource inputs must come from the native seat-aware lookup, not an inferred threshold.");

            string metaSrc = V065Code("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs");
            string tradeSrc = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs");
            string offers = V065Code("src/PlayerScope/PlayerRules/ResourceLedger.cs");
            Assert(!metaSrc.Contains("ComputeViewerBuyableAccesses", StringComparison.Ordinal) &&
                   !metaSrc.Contains("resDto.BuyableAccesses", StringComparison.Ordinal) &&
                   tradeSrc.Contains("TradeBinding.TryPartner", StringComparison.Ordinal) &&
                   tradeSrc.Contains("TradeBinding.VisibleInMarket", StringComparison.Ordinal) &&
                   tradeSrc.Contains("AffordableCount = ri.AffordableCount", StringComparison.Ordinal) &&
                   offers.Contains("DiplomaticViewerRules.KnowsMajor", StringComparison.Ordinal) &&
                   offers.Contains("link.TradeFailureFlags", StringComparison.Ordinal) &&
                   offers.Contains("offer.IncreaseTradeFailures", StringComparison.Ordinal),
                "Bridge must forward individual visible offers. Client capacity must respect contact, link and item checks.");

            var view = FieldView(1);
            view.Meta.Turn = 356;
            view.Meta.NumberOfMajorEmpires = 4;
            view.Meta.KnownFameStandings =
            [
                new() { EmpireIndex = 0 },
                new() { EmpireIndex = 1, IsSelf = true },
                new() { EmpireIndex = 2 },
                new() { EmpireIndex = 3 }
            ];
            view.Meta.EmpireInfo.CapitalSettlementIndex = 14;
            view.Settlements =
            [
                new() { SettlementGuid = 7267UL, Name = "Harappa", Status = "City", IsCapital = true, MainTerritoryIndex = 1, AttachedTerritoryIndices = { 1 } },
                new() { SettlementGuid = 7268UL, Name = "Mohenjo", Status = "City", IsCapital = false, MainTerritoryIndex = 2, AttachedTerritoryIndices = { 2 } }
            ];
            var luxury = new EmpireResourceStateDto
            {
                Name = "Luxury19",
                MapResourceName = "Resource07",
                LocalizedName = "Saffron",
                IsStrategic = false,
                HasAppeared = true,
                IsDiscovered = true,
                HaveGodAccess = false,
                ProducedAccessCount = 2m,
                ResourceDepositSupremacyRatioExact = 0.5m,
                ResourceDepositSupremacyRatio = 0.5f,
                WorldTotalDepositsCount = 7,
                SupremacyConstructionMinimum = 4m, SupremacyConstructionOptimal=5.25m,
                SupremacyRequiredCount = null,
                HasResourceSupremacy = false,
                BuyableAccesses = 3,
                WondrousTechnologyName = "Technology_Era5_Patronage",
                WondrousTechnologyKnown = true,
                WondrousTechnologyResearched = true
            };
            view.Economy.Resources = [luxury];

            bool missingIdentityRejected=false;
            try { PlayerViewBoundary.Check(view,1,view.Meta.GameId); }
            catch (InvalidDataException) { missingIdentityRejected=true; }
            Assert(missingIdentityRejected,"Unidentified construction threshold accepted.");
            luxury.WondrousDefinitionName="Extension_Wondrous_Resource07";
            PlayerViewBoundary.Check(view, 1, view.Meta.GameId);
            Assert(ResourceLedger.Required(view, luxury) == 4m,
                $"Expected resource prerequisite to match the observed catalog row, got {ResourceLedger.Required(view, luxury)}.");

            string econ = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econ.Contains("Supremacy=`2/4` (construction minimum, world access units=`7`) | Construction optimal=`5.25`", StringComparison.Ordinal) &&
                   econ.Contains("ManufactoryTech=Technology_Era5_Patronage known=True researched=True", StringComparison.Ordinal) &&
                   econ.Contains("CapitalSettlement=Harappa (`cityId=7267`)", StringComparison.Ordinal) &&
                   !econ.Contains("poolIndex=", StringComparison.Ordinal) &&
                   !econ.Contains("CapitalSettlement=#14", StringComparison.Ordinal) &&
                   !econ.Contains("LedgerBuyable", StringComparison.Ordinal),
                $"Economy panel supremacy/WondrousTechnologyKnown/CapitalSettlement mismatch:\n{econ}");

            luxury.WondrousTechnologyKnown = false;
            string econKnownFalse = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econKnownFalse.Contains("known=False researched=True", StringComparison.Ordinal),
                $"Economy panel must render WondrousTechnologyKnown=false distinctly:\n{econKnownFalse}");

            luxury.WondrousTechnologyKnown = null;
            string econKnownNull = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(!econKnownNull.Contains("known=", StringComparison.Ordinal),
                $"Economy panel must omit known= when WondrousTechnologyKnown is null:\n{econKnownNull}");

            // Never guess capital GUID when no capital settlement is marked
            view.Settlements[0].IsCapital = false;
            string rawLine = "- **Empire UI Facts (`EmpireInfo`)**: CapitalSettlement=#14";
            Assert(EnginePanelInspector.ResolveCapitalSettlementLabel(rawLine, view) == rawLine,
                "ResolveCapitalSettlementLabel must not guess a capital cityId when IsCapital is absent.");
        });

        Run("Round03C-4: FormatTransitNetwork collapses >= 6 Path=Fail links into one compact summary while keeping active links and < 6 fixtures verbatim", () =>
        {
            var view = BuildBaseEra1View();
            view.Map.ExploredTerritories = Enumerable.Range(0, 50)
                .Select(i => new TerritoryCompleteState { TerritoryIndex = i, Name = $"T{i}" })
                .ToList();

            var mixedLinks = new List<TransitLineDto>
            {
                new()
                {
                    TransitKind = "Trainline", LeftTerritoryIndex = 1, RightTerritoryIndex = 2,
                    LeftEndpointTileIndex = 10, RightEndpointTileIndex = 20,
                    TurnNumberAtFirstActivation = 200, NumberOfTradeRoad = 4,
                    TransitConnexionFlags = "SameEmpire", PathResultStatus = "Success", PathStepCount = 6
                },
                new()
                {
                    TransitKind = "PrimaryLandTransit", LeftTerritoryIndex = 2, RightTerritoryIndex = 3,
                    LeftEndpointTileIndex = 21, RightEndpointTileIndex = 31,
                    TurnNumberAtFirstActivation = 180, NumberOfTradeRoad = 2,
                    TransitConnexionFlags = "SameEmpire", PathResultStatus = "Success", PathStepCount = 5
                }
            };
            for (int f = 0; f < 8; f++)
            {
                mixedLinks.Add(new TransitLineDto
                {
                    TransitKind = "PrimaryLandTransit",
                    LeftTerritoryIndex = 3 + f,
                    RightTerritoryIndex = 41 + f,
                    LeftEndpointTileIndex = 100 + f,
                    RightEndpointTileIndex = 200 + f,
                    TransitConnexionFlags = "SameEmpire",
                    PathResultStatus = "Fail",
                    PathStepCount = null
                });
            }

            string compact = LateSocietyEconomyPanels.FormatTransitNetwork(view, mixedLinks);
            int activePos = compact.IndexOf("**[Trainline] (1)**", StringComparison.Ordinal);
            int failSummaryPos = compact.IndexOf("- **Failed/unreachable transit pairs (8)**: e.g. Terr#3->Terr#41", StringComparison.Ordinal);
            Assert(activePos >= 0 && failSummaryPos > activePos &&
                   compact.Contains("**[PrimaryLandTransit] (1)**", StringComparison.Ordinal) &&
                   compact.Contains("(+2 more) (no connected path)", StringComparison.Ordinal) &&
                   !compact.Contains("Path=`Fail`", StringComparison.Ordinal),
                $"FormatTransitNetwork must list active links first and collapse >= 6 Path=Fail links:\n{compact}");

            // Small fixture (< 6 failed links) must stay verbatim
            var smallLinks = mixedLinks.Take(7).ToList(); // 2 active + 5 failed
            string verbatim = LateSocietyEconomyPanels.FormatTransitNetwork(view, smallLinks);
            Assert(verbatim.Contains("Path=`Fail`", StringComparison.Ordinal) &&
                   !verbatim.Contains("Failed/unreachable transit pairs", StringComparison.Ordinal),
                $"FormatTransitNetwork must keep < 6 Path=Fail links verbatim:\n{verbatim}");

            // Exactly 6 failed links, 0 active links: no "(+0 more)" suffix
            var sixFailed = mixedLinks.Skip(2).Take(6).ToList();
            string onlyFailed = LateSocietyEconomyPanels.FormatTransitNetwork(view, sixFailed);
            Assert(onlyFailed.Contains("- **Failed/unreachable transit pairs (6)**: e.g. Terr#3->Terr#41", StringComparison.Ordinal) &&
                   onlyFailed.Contains("(no connected path)", StringComparison.Ordinal) &&
                   !onlyFailed.Contains("(+0 more)", StringComparison.Ordinal),
                $"FormatTransitNetwork exact-6 failed summary mismatch:\n{onlyFailed}");
        });

        Run("Round03C-5: All Round 3C owned files stay within line caps (LateSocietyEconomyPanels <= 600, all others <= 980)", () =>
        {
            (string Path, int MaxLines)[] owned =
            {
                ("src/HumankindArena.Contracts/TradeRouteDetailModels.cs", 980),
                ("src/HumankindLLMBridge/Extractors/ViewerTradeNetwork.cs", 980),
                ("src/HumankindLLMBridge/SandboxTooltipEvaluators.cs", 980),
                ("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs", 980),
                ("src/HumankindArena.CliHost/Panels/TradeNetworkPanel.cs", 980),
                ("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs", 980),
                ("src/HumankindArena.CliHost/Panels/LateSocietyEconomyPanels.cs", 600),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound03CTradeRoadsEconomicsTests.cs", 980)
            };

            foreach (var (rel, cap) in owned)
            {
                Assert(V065FileExists(rel), $"Round 3C owned file missing: {rel}");
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= cap, $"File {rel} has {lines} lines (cap {cap}).");
            }
        });
    }
}
