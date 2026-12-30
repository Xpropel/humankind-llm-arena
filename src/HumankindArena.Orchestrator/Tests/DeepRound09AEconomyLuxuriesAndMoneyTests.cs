using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static void RunDeepRound09ATests(Action<string, Action> run)
    {
        run("DeepR9A-1: Manufactured luxuries (Luxury31..34) show accurate 0 foreign offers when all known living partners are observed, and SupremacyMet=True never prints 5/unknown", () =>
        {
            var view = FieldView(1);
            view.Meta.Turn = 356;
            view.Meta.BridgeVersion = "0.6.17";
            view.Meta.NumberOfMajorEmpires = 4;
            view.Meta.KnownFameStandings =
            [
                new() { EmpireIndex = 0, IsSelf = false, IsAlive = true },
                new() { EmpireIndex = 1, IsSelf = true, IsAlive = true },
                new() { EmpireIndex = 2, IsSelf = false, IsAlive = true },
                new() { EmpireIndex = 3, IsSelf = false, IsAlive = false }
            ];
            view.Diplomacy.MajorRelations =
            [
                new()
                {
                    OtherEmpireIndex = 0, OtherEmpireName = "Egyptians", OtherIsAlive = true,
                    ExternalTrade = new TradePartnerStateDto
                    {
                        RoadStatus = "Active", TradeFailureFlags = "None",
                        IsLuxuryTradeAllowed = true, IsStrategicTradeAllowed = true,
                        Offers =
                        [
                            new()
                            {
                                ResourceName = "Luxury16", ResourceType = "Resource16", LocalizedName = "Dye",
                                IsStrategic = false, AvailableCount = 2, PurchasedCount = 1, SharedCount = 0,
                                IncreaseTradeFailures = "None", DecreaseTradeFailures = "None"
                            }
                        ]
                    }
                },
                new()
                {
                    OtherEmpireIndex = 2, OtherEmpireName = "Persians", OtherIsAlive = true,
                    ExternalTrade = new TradePartnerStateDto
                    {
                        RoadStatus = "Active", TradeFailureFlags = "None",
                        IsLuxuryTradeAllowed = true, IsStrategicTradeAllowed = true,
                        Offers = []
                    }
                },
                new()
                {
                    // Eliminated empire: TradeViewMarketTab.HideEmpireFlags hides dead empires so ExternalTrade is null.
                    OtherEmpireIndex = 3, OtherEmpireName = "Babylonians", OtherIsAlive = false,
                    ExternalTrade = null
                }
            ];

            var weapons = new EmpireResourceStateDto
            {
                Name = "Luxury31", MapResourceName = "Resource31", LocalizedName = "Weapons",
                IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                IsExtractionUnlocked = true,
                TotalAccessCount = 5f, TotalAccessCountExact = 5m,
                DepositsInOwnTerritories = 5, ExtractedInOwnTerritories = 5,
                ProducedAccessCount = 5m,
                BuyableAccesses = 0,
                Receipt = new ResourceReceiptDto { Cities = 5, Outposts = 0, Foreign = 0 },
                WondrousDefinitionName = "Extension_Wondrous_Resource31",
                WondrousTechnologyName = "Technology_Era5_Patronage",
                WondrousTechnologyKnown = true,
                WondrousTechnologyResearched = true,
                ResourceDepositSupremacyRatio = 0.5f,
                ResourceDepositSupremacyRatioExact = 0.5m,
                HasResourceSupremacy = true,
                WorldTotalDepositsCount = null,
                NativeSupremacyRequiredCount = null,
                SupremacyRequiredCount = null
            };
            var pharma = new EmpireResourceStateDto
            {
                Name = "Luxury32", MapResourceName = "Resource32", LocalizedName = "Pharmaceuticals",
                IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                IsExtractionUnlocked = true,
                TotalAccessCount = 2f, TotalAccessCountExact = 2m,
                ProducedAccessCount = 2m, BuyableAccesses = 0,
                Receipt = new ResourceReceiptDto { Cities = 2, Outposts = 0, Foreign = 0 }
            };
            var saltedBeef = new EmpireResourceStateDto
            {
                Name = "Luxury33", MapResourceName = "Resource33", LocalizedName = "Salted Beef",
                IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                IsExtractionUnlocked = true,
                TotalAccessCount = 1f, TotalAccessCountExact = 1m,
                ProducedAccessCount = 1m, BuyableAccesses = 0,
                Receipt = new ResourceReceiptDto { Cities = 1, Outposts = 0, Foreign = 0 }
            };
            var paper = new EmpireResourceStateDto
            {
                Name = "Luxury34", MapResourceName = "Resource34", LocalizedName = "Paper",
                IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                IsExtractionUnlocked = true,
                TotalAccessCount = 3f, TotalAccessCountExact = 3m,
                ProducedAccessCount = 3m, BuyableAccesses = 0,
                Receipt = new ResourceReceiptDto { Cities = 3, Outposts = 0, Foreign = 0 }
            };
            var dye = new EmpireResourceStateDto
            {
                Name = "Luxury16", MapResourceName = "Resource16", LocalizedName = "Dye",
                IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                TotalAccessCount = 1f, TotalAccessCountExact = 1m,
                ProducedAccessCount = 0m, BuyableAccesses = 1,
                Receipt = new ResourceReceiptDto { Cities = 0, Outposts = 0, Foreign = 1 }
            };
            view.Economy.Resources = [weapons, pharma, saltedBeef, paper, dye];

            // Live 0.6.17 frame must still pass PlayerViewBoundary cleanly.
            PlayerViewBoundary.Check(view, 1, view.Meta.GameId);

            string panel = EnginePanelInspector.InspectPanel(view, "economy", null);
            string[] lines = panel.Split('\n');
            string weaponsLine = lines.Single(l => l.Contains("ResourceId=`Luxury31`", StringComparison.Ordinal));
            string pharmaLine = lines.Single(l => l.Contains("ResourceId=`Luxury32`", StringComparison.Ordinal));
            string beefLine = lines.Single(l => l.Contains("ResourceId=`Luxury33`", StringComparison.Ordinal));
            string paperLine = lines.Single(l => l.Contains("ResourceId=`Luxury34`", StringComparison.Ordinal));
            string dyeLine = lines.Single(l => l.Contains("ResourceId=`Luxury16`", StringComparison.Ordinal));

            foreach (string rowLine in new[] { weaponsLine, pharmaLine, beefLine, paperLine })
            {
                Assert(!rowLine.Contains("BoughtFromForeign=", StringComparison.Ordinal) &&
                       !rowLine.Contains("Shared=", StringComparison.Ordinal) &&
                       rowLine.Contains("OpenOfferCapacity=`0` (0 observed foreign offers)", StringComparison.Ordinal) &&
                       !rowLine.Contains("BoughtFromForeign=`unknown`", StringComparison.Ordinal) &&
                       !rowLine.Contains("Shared=`unknown`", StringComparison.Ordinal) &&
                       !rowLine.Contains("OpenOfferCapacity=`unknown`", StringComparison.Ordinal),
                    $"Manufactured luxury with fully observed empty foreign market must omit default-zero BoughtFromForeign/Shared and show OpenOfferCapacity=0, not unknown:\n{rowLine}");
            }

            Assert(weaponsLine.Contains("Supremacy=`5` (supremacy met; world total omitted by native UI) | SupremacyMet=`True`", StringComparison.Ordinal) &&
                   !weaponsLine.Contains("Supremacy=`5/unknown`", StringComparison.Ordinal),
                $"Weapons with SupremacyMet=True must not render Supremacy=`5/unknown`:\n{weaponsLine}");

            // Active traded Dye row still reports partner's exact offer counts.
            Assert(dyeLine.Contains("BoughtFromForeign=`1` licenses", StringComparison.Ordinal) &&
                   !dyeLine.Contains("Shared=`unknown`", StringComparison.Ordinal) &&
                   dyeLine.Contains("OpenOfferCapacity=`1`", StringComparison.Ordinal),
                $"Traded resource Dye must keep exact offer values:\n{dyeLine}");

            // Explicit WorldTotalDepositsCount == 0 with SupremacyMet == true clarifies manufactured / no map deposits.
            weapons.WorldTotalDepositsCount = 0;
            string zeroDepositsPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(zeroDepositsPanel.Contains("Supremacy=`5` (manufactured / no map deposits; supremacy met) | SupremacyMet=`True`", StringComparison.Ordinal),
                $"WorldTotalDepositsCount=0 with SupremacyMet=True must clarify no map deposits:\n{zeroDepositsPanel}");
        });

        run("DeepR9A-2: Foreign market observation fails closed to unknown when any living partner trade ledger is missing, unavailable, corrupted, or contradicted", () =>
        {
            static EmpireCompleteHumanView MakeBaseView()
            {
                var v = BuildBaseEra1View();
                v.Meta.EmpireIndex = 1;
                v.Meta.Turn = 356;
                v.Meta.BridgeVersion = "0.6.17";
                v.Meta.NumberOfMajorEmpires = 3;
                v.Meta.KnownFameStandings =
                [
                    new() { EmpireIndex = 0, IsSelf = false, IsAlive = true },
                    new() { EmpireIndex = 1, IsSelf = true, IsAlive = true },
                    new() { EmpireIndex = 2, IsSelf = false, IsAlive = true }
                ];
                v.Economy.Resources =
                [
                    new()
                    {
                        Name = "Luxury31", MapResourceName = "Resource31", LocalizedName = "Weapons",
                        IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                        TotalAccessCount = 5f, TotalAccessCountExact = 5m, ProducedAccessCount = 5m,
                        BuyableAccesses = 0, Receipt = new ResourceReceiptDto { Cities = 5, Foreign = 0 }
                    }
                ];
                v.Diplomacy.MajorRelations =
                [
                    new() { OtherEmpireIndex = 0, OtherEmpireName = "E0", OtherIsAlive = true, ExternalTrade = new() { Offers = [] } },
                    new() { OtherEmpireIndex = 2, OtherEmpireName = "E2", OtherIsAlive = true, ExternalTrade = new() { Offers = [] } }
                ];
                return v;
            }

            // (a) Living partner E2 has null ExternalTrade -> unobserved -> must stay unknown.
            var vNullTrade = MakeBaseView();
            vNullTrade.Diplomacy.MajorRelations[1].ExternalTrade = null;
            string nullTradeOut = EnginePanelInspector.InspectPanel(vNullTrade, "economy", null);
            Assert(!EnginePanelInspector.HasObservedEmptyForeignMarket(vNullTrade, vNullTrade.Economy.Resources[0]) &&
                   nullTradeOut.Contains("BoughtFromForeign=`unknown` licenses | Shared=`unknown`", StringComparison.Ordinal) &&
                   nullTradeOut.Contains("OpenOfferCapacity=`unknown`", StringComparison.Ordinal),
                $"Missing ExternalTrade for living partner must fail closed to unknown:\n{nullTradeOut}");

            // (b) Known partner missing from MajorRelations -> must stay unknown.
            var vMissingRel = MakeBaseView();
            vMissingRel.Diplomacy.MajorRelations.RemoveAt(1);
            Assert(!EnginePanelInspector.HasObservedEmptyForeignMarket(vMissingRel, vMissingRel.Economy.Resources[0]),
                "Missing relation for known partner must fail closed to unknown.");

            // (c) Contradictory positive BuyableAccesses or Receipt.Foreign -> must stay unknown.
            var vContraBuy = MakeBaseView();
            vContraBuy.Economy.Resources[0].BuyableAccesses = 2;
            Assert(!EnginePanelInspector.HasObservedEmptyForeignMarket(vContraBuy, vContraBuy.Economy.Resources[0]),
                "Positive BuyableAccesses must fail closed rather than display 0.");

            var vContraForeign = MakeBaseView();
            vContraForeign.Economy.Resources[0].Receipt!.Foreign = 1;
            Assert(!EnginePanelInspector.HasObservedEmptyForeignMarket(vContraForeign, vContraForeign.Economy.Resources[0]),
                "Positive Receipt.Foreign must fail closed rather than display 0.");

            // (d) Corrupted matching offer (PurchasedCount < 0) -> must stay unknown.
            var vCorruptOffer = MakeBaseView();
            vCorruptOffer.Diplomacy.MajorRelations[0].ExternalTrade!.Offers.Add(new TradedResourceOfferDto
            {
                ResourceName = "Luxury31", ResourceType = "Resource31", PurchasedCount = -1, AvailableCount = 0
            });
            Assert(!EnginePanelInspector.HasObservedEmptyForeignMarket(vCorruptOffer, vCorruptOffer.Economy.Resources[0]),
                "Corrupted negative PurchasedCount offer must fail closed to unknown.");

            // (e) Pre-contact Turn 1 (self only): requires explicit live BuyableAccesses == 0.
            var vPreContact = MakeBaseView();
            vPreContact.Meta.KnownFameStandings = [new() { EmpireIndex = 1, IsSelf = true, IsAlive = true }];
            vPreContact.Diplomacy.MajorRelations.Clear();
            vPreContact.Economy.Resources[0].BuyableAccesses = null;
            Assert(!EnginePanelInspector.HasObservedEmptyForeignMarket(vPreContact, vPreContact.Economy.Resources[0]),
                "Pre-contact frame without live BuyableAccesses=0 must stay unknown.");
            vPreContact.Economy.Resources[0].BuyableAccesses = 0;
            Assert(EnginePanelInspector.HasObservedEmptyForeignMarket(vPreContact, vPreContact.Economy.Resources[0]),
                "Pre-contact live frame with BuyableAccesses=0 should report observed 0 foreign offers.");
        });

        run("DeepR9A-3: Economy panel strips truncated mid-sentence Luxury and Wondrous Manufactory flavor lore while preserving mechanical effects", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 1;
            view.Meta.Turn = 356;
            view.Meta.BridgeVersion = "0.6.17";
            view.Economy.Resources =
            [
                new() { Name = "Luxury11", MapResourceName = "Resource11", LocalizedName = "Salt", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false, WondrousDefinitionName = "Extension_Wondrous_Resource11" },
                new() { Name = "Luxury29", MapResourceName = "Resource29", LocalizedName = "Mercury", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false, WondrousDefinitionName = "Extension_Wondrous_Resource29" },
                new() { Name = "Luxury30", MapResourceName = "Resource30", LocalizedName = "Silver", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false, WondrousDefinitionName = "Extension_Wondrous_Resource30" },
                new() { Name = "Luxury31", MapResourceName = "Resource31", LocalizedName = "Weapons", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false, WondrousDefinitionName = "Extension_Wondrous_Resource31" },
                new() { Name = "Luxury32", MapResourceName = "Resource32", LocalizedName = "Pharmaceuticals", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false },
                new() { Name = "Luxury33", MapResourceName = "Resource33", LocalizedName = "Salted Beef", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false },
                new() { Name = "Luxury34", MapResourceName = "Resource34", LocalizedName = "Paper", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false }
            ];

            string panel = EnginePanelInspector.InspectPanel(view, "economy", null);

            string[] forbiddenLoreSnippets =
            {
                "A potent metal",
                "heal fract",
                "Well known to the an",
                "Weapons created from the",
                "Mass produced in the Arms Factory",
                "A modern marvel from the Pharmaceutical",
                "Cured to prevent spoiling",
                "Produced from the pulp of plant fibers",
                "Seasoned food adds flavor",
                "will be named after this city"
            };
            foreach (string lore in forbiddenLoreSnippets)
            {
                Assert(!panel.Contains(lore, StringComparison.OrdinalIgnoreCase),
                    $"Economy panel must strip luxury/wondrous flavor lore `{lore}`:\n{panel}");
            }

            // Verify clean mechanical effects survive when asset bundles are present on this machine.
            string? saltFx = EnginePanelInspector.ResolveCompactLuxuryEffect("Luxury11", "Resource11");
            if (!string.IsNullOrEmpty(saltFx))
            {
                Assert(panel.Contains(saltFx, StringComparison.Ordinal),
                    $"Economy panel must preserve mechanical luxury effect `{saltFx}`:\n{panel}");
            }
            string? weaponsManuFx = EnginePanelInspector.ResolveCleanWondrousEffect("Extension_Wondrous_Resource31");
            if (!string.IsNullOrEmpty(weaponsManuFx))
            {
                Assert(panel.Contains(weaponsManuFx, StringComparison.Ordinal) &&
                       !weaponsManuFx.Contains("Weapons created", StringComparison.OrdinalIgnoreCase),
                    $"Weapons Manufactory must preserve mechanical effect without flavor lore: `{weaponsManuFx}`");
            }
        });

        run("DeepR9A-4: Short-Supplied / Zero-Delivery Foreign Licenses 1-line summary surfaces dead licenses by partner with DropTypeLinkUpkeep, trade_buy reduce pointer, and strict FoW", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 1;
            view.Meta.Turn = 356;
            view.Meta.BridgeVersion = "0.6.17";
            view.Meta.NumberOfMajorEmpires = 4;
            view.Meta.KnownFameStandings =
            [
                new() { EmpireIndex = 0, IsSelf = false, IsAlive = true },
                new() { EmpireIndex = 1, IsSelf = true, IsAlive = true },
                new() { EmpireIndex = 2, IsSelf = false, IsAlive = true }
            ];
            view.Economy.MoneyNet = 1000f;
            view.Economy.MoneyNetExact = 1000m;
            view.Economy.UnitCollectionUpkeep = 50f;
            view.Economy.UnitCollectionUpkeepExact = 50m;
            view.Economy.TradeUpkeep = 62.78f;
            view.Economy.TradeUpkeepExact = 62.78m;
            view.Economy.Resources =
            [
                new() { Name = "Strategic04", MapResourceName = "Resource44", LocalizedName = "Coal", IsStrategic = true, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false },
                new() { Name = "Luxury16", MapResourceName = "Resource16", LocalizedName = "Dye", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false },
                new() { Name = "Luxury21", MapResourceName = "Resource21", LocalizedName = "Incense", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false },
                new() { Name = "Luxury26", MapResourceName = "Resource26", LocalizedName = "Ambergris", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false },
                new() { Name = "Luxury18", MapResourceName = "Resource18", LocalizedName = "Marble", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false },
                // Unrevealed future strategic: must NEVER leak into the summary.
                new() { Name = "Strategic08", MapResourceName = "Resource48", LocalizedName = "Uranium", IsStrategic = true, HasAppeared = false, IsDiscovered = false, HaveGodAccess = false }
            ];
            view.Diplomacy.MajorRelations =
            [
                new()
                {
                    OtherEmpireIndex = 0, OtherEmpireName = "Egyptians", OtherIsAlive = true,
                    ExternalTrade = new TradePartnerStateDto
                    {
                        RoadStatus = "Active", TradeFailureFlags = "None",
                        CurrentUpkeep = 62.78f, CurrentUpkeepExact = 62.78m,
                        DecreaseResourceUpkeep = 48.72f, DecreaseResourceUpkeepExact = 48.72m,
                        HasUpkeepPreview = true,
                        Offers =
                        [
                            new() { ResourceName = "Strategic04", ResourceType = "Resource44", LocalizedName = "Coal", IsStrategic = true, PurchasedCount = 1, AvailableCount = 0, ValidAccesses = [], FrozenAccesses = [new() { Value = 1 }] },
                            new() { ResourceName = "Luxury16", ResourceType = "Resource16", LocalizedName = "Dye", IsStrategic = false, PurchasedCount = 2, AvailableCount = 0, ValidAccesses = [new() { Value = 2, ShortSupply = 2 }], FrozenAccesses = [] },
                            new() { ResourceName = "Luxury21", ResourceType = "Resource21", LocalizedName = "Incense", IsStrategic = false, PurchasedCount = 3, AvailableCount = 0, ValidAccesses = [new() { Value = 3, ShortSupply = 3 }], FrozenAccesses = [] },
                            new() { ResourceName = "Luxury26", ResourceType = "Resource26", LocalizedName = "Ambergris", IsStrategic = false, PurchasedCount = 2, AvailableCount = 0, ValidAccesses = [], FrozenAccesses = [new() { Value = 2 }] },
                            // Fully delivered license: must NOT appear in short-supplied summary.
                            new() { ResourceName = "Luxury18", ResourceType = "Resource18", LocalizedName = "Marble", IsStrategic = false, PurchasedCount = 2, AvailableCount = 2, ValidAccesses = [new() { Value = 2 }], FrozenAccesses = [] },
                            // Unrevealed future resource: must NEVER leak.
                            new() { ResourceName = "Strategic08", ResourceType = "Resource48", LocalizedName = "Uranium", IsStrategic = true, PurchasedCount = 1, AvailableCount = 0, ValidAccesses = [], FrozenAccesses = [new() { Value = 1 }] }
                        ]
                    }
                },
                new()
                {
                    OtherEmpireIndex = 2, OtherEmpireName = "Persians", OtherIsAlive = true,
                    ExternalTrade = new TradePartnerStateDto
                    {
                        RoadStatus = "Active", TradeFailureFlags = "None",
                        CurrentUpkeep = 15f, CurrentUpkeepExact = 15m,
                        DecreaseResourceUpkeep = 8.5f, DecreaseResourceUpkeepExact = 8.5m,
                        Offers =
                        [
                            // Partial delivery (1/3)
                            new() { ResourceName = "Luxury18", ResourceType = "Resource18", LocalizedName = "Marble", IsStrategic = false, PurchasedCount = 3, AvailableCount = 1, ValidAccesses = [new() { Value = 3, ShortSupply = 2 }], FrozenAccesses = [] }
                        ]
                    }
                },
                new()
                {
                    // Unmet empire E3: must NEVER leak.
                    OtherEmpireIndex = 3, OtherEmpireName = "UnmetSecret", OtherIsAlive = true,
                    ExternalTrade = new TradePartnerStateDto
                    {
                        RoadStatus = "Active", TradeFailureFlags = "None",
                        CurrentUpkeep = 99f, CurrentUpkeepExact = 99m,
                        Offers =
                        [
                            new() { ResourceName = "Luxury16", ResourceType = "Resource16", LocalizedName = "Dye", IsStrategic = false, PurchasedCount = 4, AvailableCount = 0, ValidAccesses = [], FrozenAccesses = [new() { Value = 4 }] }
                        ]
                    }
                }
            ];

            string panel = EnginePanelInspector.InspectPanel(view, "economy", null);
            string summaryLine = panel.Split('\n').Single(l => l.Contains("Short-Supplied / Zero-Delivery Foreign Licenses", StringComparison.Ordinal));
            Assert(summaryLine.Contains("`5` type(s); `4` zero-delivered", StringComparison.Ordinal) &&
                   summaryLine.Contains("E0 Egyptians (Road=`Active`, CurrentUpkeep=`-62.78/t`, DropTypeLinkUpkeep=`-48.72/t`):", StringComparison.Ordinal) &&
                   summaryLine.Contains("Dye(`Resource16`) `0/2`", StringComparison.Ordinal) &&
                   summaryLine.Contains("Incense(`Resource21`) `0/3`", StringComparison.Ordinal) &&
                   summaryLine.Contains("Ambergris(`Resource26`) `0/2`", StringComparison.Ordinal) &&
                   summaryLine.Contains("Coal(`Resource44`) `0/1`", StringComparison.Ordinal) &&
                   summaryLine.Contains("E2 Persians (Road=`Active`, CurrentUpkeep=`-15/t`, DropTypeLinkUpkeep=`-8.5/t`): Marble(`Resource18`) `1/3`", StringComparison.Ordinal) &&
                   summaryLine.Contains("trade_buy(empireId=<id>, op=\"reduce\", resource=\"<id>\", count=0)", StringComparison.Ordinal) &&
                   !summaryLine.Contains("Uranium", StringComparison.Ordinal) &&
                   !summaryLine.Contains("Resource48", StringComparison.Ordinal) &&
                   !summaryLine.Contains("UnmetSecret", StringComparison.Ordinal) &&
                   !summaryLine.Contains("E3", StringComparison.Ordinal),
                $"Short-supplied foreign licenses summary mismatch:\n{summaryLine}");

            // When all licenses are fully delivered or have unknown delivery, omit the summary line completely.
            view.Diplomacy.MajorRelations[0].ExternalTrade!.Offers.Clear();
            view.Diplomacy.MajorRelations[1].ExternalTrade!.Offers[0].ValidAccesses = null;
            view.Diplomacy.MajorRelations[1].ExternalTrade!.Offers[0].FrozenAccesses = null;
            string cleanPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(!cleanPanel.Contains("Short-Supplied / Zero-Delivery Foreign Licenses", StringComparison.Ordinal),
                $"Summary line must be omitted when no measured short-supplied licenses exist:\n{cleanPanel}");
        });

        run("DeepR9A-5: UnitemizedDifference reconciles both [Percent] and non-settlement non-[Percent] live MoneyBreakdown modifiers cleanly without fabricating OtherEmpireModifiers", () =>
        {
            var view = BuildBaseEra1View();
            view.Economy.MoneyNet = 1642.359f;
            view.Economy.MoneyNetExact = 1642.359m;
            view.Economy.UnitCollectionUpkeep = 100f;
            view.Economy.UnitCollectionUpkeepExact = 100m;
            view.Economy.TradeUpkeep = 62.78f;
            view.Economy.TradeUpkeepExact = 62.78m;
            view.Economy.MoneyBreakdown =
            [
                new() { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = 600f, GainExact = 600m },
                new() { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = 400f, GainExact = 400m },
                // Tag_Empire_Major [Sub] rows mirror StandingArmyUpkeep (-100) and ForeignTradeLicenseUpkeep (-62.78)
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Sub", Gain = -100f, GainExact = -100m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Sub", Gain = -62.78f, GainExact = -62.78m },
                // [Percent] modifiers summing to +535.139
                new() { Label = "Effect_EmpireBonus_TradeMoney", DescriptorName = "Effect_EmpireBonus_TradeMoney", SourceType = "MajorEmpire", Operation = "Percent", Gain = 535.139f, GainExact = 535.139m },
                // Non-settlement non-[Percent] empire modifiers summing to +270 (+220 Legacy Trait + +50 Tag_Empire_Major [Add] e.g. BonusMoneyNet / LowUpkeepReduction)
                new() { Label = "Effect_LegacyTrait_Era3_GhanaEmpire", DescriptorName = "Effect_LegacyTrait_Era3_GhanaEmpire", SourceType = "MajorEmpire", Operation = "Add", Gain = 220f, GainExact = 220m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Add", Gain = 50f, GainExact = 50m }
            ];

            string panel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(panel.Contains("UnitemizedDifference=`+805.139/t`", StringComparison.Ordinal) &&
                   panel.Contains("[[Percent] modifier sum=`+535.139` across 1 modifier(s)]", StringComparison.Ordinal) &&
                   panel.Contains("[Non-settlement non-[Percent] modifier sum=`+270` across 2 modifier(s):", StringComparison.Ordinal) &&
                   panel.Contains("Effect_LegacyTrait_Era3_GhanaEmpire", StringComparison.Ordinal) &&
                   panel.Contains("`+220`", StringComparison.Ordinal) &&
                   panel.Contains("Tag_Empire_Major [Add]: `+50`", StringComparison.Ordinal) &&
                   panel.Contains("; reconciles to MoneyNet]", StringComparison.Ordinal) &&
                   !panel.Contains("OtherEmpireModifiers=", StringComparison.Ordinal),
                $"Expected exact +535.139 [Percent] + +270 non-settlement reconciliation to MoneyNet:\n{panel}");

            // When [Percent] alone leaves an unexplained gap with no non-settlement modifiers present, state the remaining gap honestly.
            view.Economy.MoneyBreakdown.RemoveAt(view.Economy.MoneyBreakdown.Count - 1);
            view.Economy.MoneyBreakdown.RemoveAt(view.Economy.MoneyBreakdown.Count - 1);
            string unmatched = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(unmatched.Contains("[[Percent] modifier sum=`+535.139` across 1 modifier(s)]", StringComparison.Ordinal) &&
                   unmatched.Contains("[Remaining non-[Percent] delta=`+270/t` (outside itemized non-settlement modifiers)]", StringComparison.Ordinal),
                $"Unexplained non-[Percent] residual must be labeled honestly without guessing:\n{unmatched}");
        });

        run("DeepR9A-6: Round 9A files obey strict Bridge hygiene (zero LocalEmpire/EffectMapper/ReceivedCount/SupremacyRequiredCount) and <= 980 line ceilings", () =>
        {
            string metaSrc = V065Code("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs");
            string receiptSrc = V065Code("src/HumankindLLMBridge/ResourceReceipt.cs");

            Assert(!metaSrc.Contains("LocalEmpire", StringComparison.Ordinal) &&
                   !metaSrc.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !metaSrc.Contains(".ReceivedCount =", StringComparison.Ordinal) &&
                   !metaSrc.Contains("SupremacyRequiredCount =", StringComparison.Ordinal) &&
                   !metaSrc.Contains("resDto.BuyableAccesses", StringComparison.Ordinal) &&
                   V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs")
                       .Contains("TradeBinding.TryPartner(myExternalTrades", StringComparison.Ordinal) &&
                   V065Code("src/PlayerScope/BridgeGuard/TradeBinding.cs")
                       .Contains("partner>=rows.Length", StringComparison.Ordinal) &&
                   V065Code("src/PlayerScope/PlayerRules/ResourceLedger.cs")
                       .Contains("rows[0].ExternalTrade?.Offers==null", StringComparison.Ordinal) &&
                   !receiptSrc.Contains("LocalEmpire", StringComparison.Ordinal) &&
                   !receiptSrc.Contains(".ReceivedCount =", StringComparison.Ordinal),
                "Bridge hygiene, partner-array identity or incomplete market coverage guard violated.");

            (string Path, int Cap)[] owned =
            {
                ("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs", 970),
                ("src/HumankindLLMBridge/ResourceReceipt.cs", 980),
                ("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs", 980),
                ("src/HumankindArena.CliHost/Panels/ResourceReceipts.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound09AEconomyLuxuriesAndMoneyTests.cs", 980)
            };
            foreach (var (path, cap) in owned)
            {
                Assert(V065FileExists(path), $"Missing Round 9A file: {path}");
                int lines = V065LineCount(path);
                Assert(lines > 0 && lines <= cap, $"{path} has {lines} lines (cap {cap}).");
            }
        });
    }
}
