using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static void RunDeepRound08DTests(Action<string, Action> run)
    {
        run("DeepR8D-1: Diplomacy panel hoists partner LinkUpkeepAfterRemovingType & NextNewTypeLinkUpkeep, deduplicates EmpireTotalAccess across Horses/Copper, strips truncated Luxury flavor lore, and collapses export-only rows", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.6.17";
            view.Meta.EmpireIndex = 1;
            view.Meta.Turn = 356;
            view.Meta.IsAlive = true;
            view.Meta.KnownFameStandings = new()
            {
                new() { EmpireIndex = 0, IsSelf = false, IsAlive = true },
                new() { EmpireIndex = 1, IsSelf = true, IsAlive = true },
                new() { EmpireIndex = 2, IsSelf = false, IsAlive = true }
            };
            view.Economy.Resources = new()
            {
                new() { Name = "Strategic01", MapResourceName = "Resource01", LocalizedName = "Horses", IsStrategic = true, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false, TotalAccessCount = 58f, TotalAccessCountExact = 58m },
                new() { Name = "Strategic02", MapResourceName = "Resource02", LocalizedName = "Copper", IsStrategic = true, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false, TotalAccessCount = 58f, TotalAccessCountExact = 58m },
                new() { Name = "Strategic03", MapResourceName = "Resource03", LocalizedName = "Iron", IsStrategic = true, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false, TotalAccessCount = 63f, TotalAccessCountExact = 63m },
                new() { Name = "Luxury11", MapResourceName = "Resource11", LocalizedName = "Salt", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false, TotalAccessCount = 15f, TotalAccessCountExact = 15m },
                new() { Name = "Luxury15", MapResourceName = "Resource15", LocalizedName = "Saffron", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false, TotalAccessCount = 5f, TotalAccessCountExact = 5m },
                new() { Name = "Luxury16", MapResourceName = "Resource16", LocalizedName = "Dye", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false, TotalAccessCount = 10f, TotalAccessCountExact = 10m },
                new() { Name = "Luxury21", MapResourceName = "Resource21", LocalizedName = "Incense", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false, TotalAccessCount = 6f, TotalAccessCountExact = 6m },
                new() { Name = "Luxury26", MapResourceName = "Resource26", LocalizedName = "Ambergris", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false, TotalAccessCount = 4f, TotalAccessCountExact = 4m },
                new() { Name = "Luxury29", MapResourceName = "Resource29", LocalizedName = "Mercury", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false, TotalAccessCount = 3f, TotalAccessCountExact = 3m },
                new() { Name = "Luxury30", MapResourceName = "Resource30", LocalizedName = "Obsidian", IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false, TotalAccessCount = 2f, TotalAccessCountExact = 2m }
            };

            static TradedResourceOfferDto DeliveredOffer(string type, string name, string loc, bool strat, int avail, int bought) => new()
            {
                ResourceType = type,
                ResourceName = name,
                LocalizedName = loc,
                IsStrategic = strat,
                AvailableCount = avail,
                PurchasedCount = bought,
                AffordableCount = avail - bought,
                SharedCount = 0,
                MoneyCost = 40f,
                MoneyCostExact = 40m,
                IncreaseTradeFailures = avail > bought ? "None" : "NoMoreResourcesToBuy",
                DecreaseTradeFailures = "None",
                ValidAccesses = new() { new() { Value = bought, ShortSupply = 0, LeechedResources = 0 } },
                FrozenAccesses = new()
            };

            view.Diplomacy.GrievanceViewerEmpireIndex = 1;
            view.Diplomacy.MajorRelations = new()
            {
                new()
                {
                    OtherEmpireIndex = 0, OtherEmpireName = "Indians", OtherFactionName = "Civilization_Era6_Indians",
                    OtherEraIndex = 6, OtherIsAlive = true, IsFullyKnown = true, DiplomaticState = "Alliance",
                    ActiveAgreements = "FreeTrade",
                    CurrentLevels = new() { Economical = "FreeTrade" },
                    ExternalTrade = new TradePartnerStateDto
                    {
                        RoadStatus = "Active", TradeFailureFlags = "None",
                        IsLuxuryTradeAllowed = true, IsStrategicTradeAllowed = true,
                        CurrentUpkeep = 62.78f, CurrentUpkeepExact = 62.78m,
                        IncreaseResourceUpkeep = 78.08f, IncreaseResourceUpkeepExact = 78.08m,
                        DecreaseResourceUpkeep = 48.72f, DecreaseResourceUpkeepExact = 48.72m,
                        UpkeepPreview = 62.78f, UpkeepPreviewExact = 62.78m,
                        HasUpkeepPreview = true,
                        Offers = new()
                        {
                            DeliveredOffer("Resource01", "Strategic01", "Horses", true, 5, 10),
                            DeliveredOffer("Resource02", "Strategic02", "Copper", true, 6, 13),
                            new() { ResourceType = "Resource03", ResourceName = "Strategic03", LocalizedName = "Iron", IsStrategic = true, AvailableCount = 0, PurchasedCount = 0, SharedCount = 0, OtherPurchasedCount = 1, IncreaseTradeFailures = "NoExtractor", DecreaseTradeFailures = "InvalidAmountSelected" },
                            DeliveredOffer("Resource11", "Luxury11", "Salt", false, 3, 3),
                            DeliveredOffer("Resource15", "Luxury15", "Saffron", false, 1, 1),
                            DeliveredOffer("Resource16", "Luxury16", "Dye", false, 2, 2),
                            DeliveredOffer("Resource21", "Luxury21", "Incense", false, 3, 3),
                            DeliveredOffer("Resource26", "Luxury26", "Ambergris", false, 2, 2),
                            DeliveredOffer("Resource29", "Luxury29", "Mercury", false, 2, 2),
                            DeliveredOffer("Resource30", "Luxury30", "Obsidian", false, 1, 1)
                        }
                    }
                },
                new()
                {
                    OtherEmpireIndex = 2, OtherEmpireName = "Brazilians", OtherFactionName = "Civilization_Era6_Brazilians",
                    OtherEraIndex = 6, OtherIsAlive = true, IsFullyKnown = true, DiplomaticState = "War", IsAtWar = true,
                    ActiveAgreements = "FreeTrade",
                    CurrentLevels = new() { Economical = "FreeTrade" },
                    ExternalTrade = new TradePartnerStateDto
                    {
                        RoadStatus = "Active", TradeFailureFlags = "None",
                        IsLuxuryTradeAllowed = true, IsStrategicTradeAllowed = true,
                        CurrentUpkeep = 0f, CurrentUpkeepExact = 0m,
                        IncreaseResourceUpkeep = 27.04f, IncreaseResourceUpkeepExact = 27.04m,
                        DecreaseResourceUpkeep = 0f, DecreaseResourceUpkeepExact = 0m,
                        UpkeepPreview = 0f, UpkeepPreviewExact = 0m,
                        HasUpkeepPreview = true,
                        Offers = new()
                        {
                            new() { ResourceType = "Resource01", ResourceName = "Strategic01", LocalizedName = "Horses", IsStrategic = true, AvailableCount = 11, PurchasedCount = 0, AffordableCount = 11, MoneyCost = 50f, MoneyCostExact = 50m, IncreaseTradeFailures = "None", DecreaseTradeFailures = "InvalidAmountSelected" },
                            new() { ResourceType = "Resource02", ResourceName = "Strategic02", LocalizedName = "Copper", IsStrategic = true, AvailableCount = 12, PurchasedCount = 0, AffordableCount = 12, MoneyCost = 50f, MoneyCostExact = 50m, IncreaseTradeFailures = "None", DecreaseTradeFailures = "InvalidAmountSelected" },
                            new() { ResourceType = "Resource11", ResourceName = "Luxury11", LocalizedName = "Salt", IsStrategic = false, AvailableCount = 3, PurchasedCount = 0, AffordableCount = 3, MoneyCost = 40f, MoneyCostExact = 40m, IncreaseTradeFailures = "None", DecreaseTradeFailures = "InvalidAmountSelected" },
                            new() { ResourceType = "Resource21", ResourceName = "Luxury21", LocalizedName = "Incense", IsStrategic = false, AvailableCount = 3, PurchasedCount = 0, AffordableCount = 3, MoneyCost = 40f, MoneyCostExact = 40m, IncreaseTradeFailures = "None", DecreaseTradeFailures = "InvalidAmountSelected" }
                        }
                    }
                }
            };

            static int Occurrences(string text, string needle) => text.Split(needle, StringSplitOptions.None).Length - 1;

            string fullDip = EnginePanelInspector.InspectPanel(view, "diplomacy", null);

            // (a) Un-targeted diplomacy overview uses concise per-partner trade summary pointing to trade/diplomacy targetId
            Assert(Occurrences(fullDip, "LinkUpkeepAfterRemovingType=`-48.72/t`") == 1 &&
                   !fullDip.Contains("(forecast for removing this entire type)", StringComparison.Ordinal) &&
                   Occurrences(fullDip, "ForecastLinkUpkeep=") == 0 &&
                   fullDip.Contains("NextNewTypeLinkUpkeep=`-27.04/t` (`+27.04/t` vs current)", StringComparison.Ordinal) &&
                   fullDip.Contains("view_panel(tab=\"trade\", targetId=\"0\")", StringComparison.Ordinal) &&
                   fullDip.Contains("view_panel(tab=\"diplomacy\", targetId=\"0\")", StringComparison.Ordinal),
                $"Expected compact overview trade summary with hoisted LinkUpkeepAfterRemovingType & NextNewTypeLinkUpkeep:\n{fullDip}");

            // (b) Targeted partner E0 renders full offer table with hoisted LinkUpkeepAfterRemovingType, single Trade Columns Legend,
            // lore-free Luxury rows, and collapsed export-only Iron
            string e0Dip = EnginePanelInspector.InspectPanel(view, "diplomacy", "0");
            Assert(Occurrences(e0Dip, "LinkUpkeepAfterRemovingType=`-48.72/t`") == 1 &&
                   Occurrences(e0Dip, "[ResourceId=Strategic01, EmpireTotalAccess=58]") == 1 &&
                   Occurrences(e0Dip, "[ResourceId=Strategic02, EmpireTotalAccess=58]") == 1 &&
                   Occurrences(e0Dip, "[ResourceId=Luxury11, EmpireTotalAccess=15]") == 1 &&
                   Occurrences(e0Dip, "*Trade Columns Legend*") == 1 &&
                   !e0Dip.Contains("Seasoned food", StringComparison.OrdinalIgnoreCase) &&
                   !e0Dip.Contains("salt's grea", StringComparison.OrdinalIgnoreCase) &&
                   e0Dip.Contains("Partner Imports From You", StringComparison.Ordinal) &&
                   e0Dip.Contains("Iron (`Resource03`) x1", StringComparison.Ordinal) &&
                   !e0Dip.Contains("Trade `Resource03`", StringComparison.Ordinal),
                $"Expected lore-free Luxury rows, single Trade Columns Legend, and collapsed export-only Iron on targeted E0:\n{e0Dip}");

            // (d) Single-partner targetId="2" still renders self-contained EmpireTotalAccess & Luxury Per-Copy Bonus
            string e2Dip = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            Assert(e2Dip.Contains("[ResourceId=Strategic01, EmpireTotalAccess=58]", StringComparison.Ordinal) &&
                   e2Dip.Contains("[ResourceId=Strategic02, EmpireTotalAccess=58]", StringComparison.Ordinal) &&
                   !e2Dip.Contains("Seasoned food", StringComparison.OrdinalIgnoreCase),
                $"Single-partner diplomacy view must remain self-contained:\n{e2Dip}");

            // (e) StripFlavorLoreParenthetical strips truncated & closed lore prose while preserving mechanical parentheticals
            Assert(EnginePanelInspector.StripFlavorLoreParenthetical("+2 Food on each City (Seasoned food adds flavor, but salt's grea...") == "+2 Food on each City" &&
                   EnginePanelInspector.StripFlavorLoreParenthetical("+3 Money on each City (Aromatic resins burned in temples across the empire.)") == "+3 Money on each City" &&
                   EnginePanelInspector.StripFlavorLoreParenthetical("+10% FameGainBonus (additive percentage points in Fame * (1 + FameGainBonus), e.g. +0.1 = +10%)")!.Contains("additive percentage points", StringComparison.Ordinal),
                "StripFlavorLoreParenthetical must strip flavor prose and keep mechanical parentheticals.");
        });

        run("DeepR8D-2: City-less NoCity rebel minor collapses uniform 9-treaty NoCity block while city-owning minor preserves all treaties", () =>
        {
            var rebel = new MinorFactionRelationDto
            {
                MinorEmpireIndex = 7, Name = "Rebels from the Brazilians", IsPeaceful = false, Status = "Young",
                PatronizeFailures = "NoCity",
                EnactTreatyFailures = new()
                {
                    "OpenContact=NoCity", "TradingCharter=NoCity", "MercenaryCharter=NoCity",
                    "ScienceCollaboration=NoCity", "ProfitSharing=NoCity", "PrivilegedContract=NoCity",
                    "CulturalExchange=NoCity", "Puppet=NoCity", "Assimilate=NoCity"
                },
                EnactTreatyCosts = new() { 100f, 200f, 200f, 200f, 400f, 400f, 400f, 800f, 800f }
            };
            var normal = new MinorFactionRelationDto
            {
                MinorEmpireIndex = 4, Name = "Nok", IsPeaceful = true, Status = "Zenith",
                PatronizeFailures = "None",
                EnactTreatyFailures = new()
                {
                    "OpenContact=None", "TradingCharter=NotEnoughInfluence", "Assimilate=MinorPatronizationNotHighEnough"
                },
                EnactTreatyCosts = new() { 139f, 279f, 1114f }
            };

            string rebelDetail = EnginePanelInspector.FormatMinorPatronagePanelDetail(rebel, 500f, 500m);
            string normalDetail = EnginePanelInspector.FormatMinorPatronagePanelDetail(normal, 500f, 500m);
            Assert(rebelDetail.Contains("EnactTreaties=[All 9 treaties blocked: flags=`NoCity`]", StringComparison.Ordinal) &&
                   !rebelDetail.Contains("OpenContact(cost=", StringComparison.Ordinal) &&
                   normalDetail.Contains("OpenContact(cost=`139` Inf)", StringComparison.Ordinal) &&
                   normalDetail.Contains("Assimilate(cost=`1114` Inf, flags=`MinorPatronizationNotHighEnough`)", StringComparison.Ordinal),
                $"Minor treaty compaction mismatch.\nRebel: {rebelDetail}\nNormal: {normalDetail}");
        });

        run("DeepR8D-3: Civics panel strips flavor lore prose across 30+ enacted/available/locked laws while preserving every civic ID, choice, status, cost, IdeologyShift, and mechanical effect", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.6.17";
            view.Meta.Turn = 356;
            view.Economy.InfluenceStock = 8500f;
            view.Economy.InfluenceStockExact = 8500m;
            view.CultureAndCivics.EnactCivicInfluenceCost = 1240f;
            view.CultureAndCivics.EnactCivicInfluenceCostExact = 1240m;
            view.CultureAndCivics.CancelCivicInfluenceCost = 1520f;
            view.CultureAndCivics.CancelCivicInfluenceCostExact = 1520m;
            view.CultureAndCivics.CanAffordEnactCivic = true;
            view.CultureAndCivics.CanAffordCancelCivic = true;
            view.CultureAndCivics.Civics = new();

            // Add 28 enacted/locked civics plus real pure-ideology & mechanical laws
            view.CultureAndCivics.Civics.Add(new CivicStateDto
            {
                DefinitionName = "Civics_Economy01", LocalizedName = "Fundamental Values",
                Status = "Available", CanEnactNow = true, IsReversible = true,
                Choices = new()
                {
                    new() { ChoiceIndex = 0, Name = "Civics_Economy01_Choice01", LocalizedName = "Public Security", ShiftAxis = "Order", LocalizedShiftAxis = "Order", ShiftDelta = 3, IdeologicalShift = "Order +3" },
                    new() { ChoiceIndex = 1, Name = "Civics_Economy01_Choice02", LocalizedName = "Public Happiness", ShiftAxis = "Order", LocalizedShiftAxis = "Order", ShiftDelta = -3, IdeologicalShift = "Order -3" }
                }
            });
            view.CultureAndCivics.Civics.Add(new CivicStateDto
            {
                DefinitionName = "Civics_Society02", LocalizedName = "Colonization",
                Status = "Enacted", ActiveChoiceName = "Civics_Society02_Choice01", LocalizedActiveChoiceName = "Vassal Colonies",
                IsReversible = true, CancelFailureFlags = "None",
                Choices = new()
                {
                    new() { ChoiceIndex = 0, Name = "Civics_Society02_Choice01", LocalizedName = "Vassal Colonies", ShiftAxis = "Geopolitical", LocalizedShiftAxis = "Geopolitical", ShiftDelta = -5, EffectLines = new() { "+10 Stability on Territories (A grand colonial charter binding distant provinces to the capital crown.)" } },
                    new() { ChoiceIndex = 1, Name = "Civics_Society02_Choice02", LocalizedName = "Naturalized Colonies", ShiftAxis = "Geopolitical", LocalizedShiftAxis = "Geopolitical", ShiftDelta = 5, EffectLines = new() { "Pure flavor prose describing historic customs without any gameplay bonus at all." } }
                }
            });
            for (int i = 1; i <= 28; i++)
            {
                bool enacted = i <= 20;
                view.CultureAndCivics.Civics.Add(new CivicStateDto
                {
                    DefinitionName = $"Civics_TestLaw{i:00}",
                    LocalizedName = $"Test Law {i}",
                    Status = enacted ? "Enacted" : "Unknown",
                    ActiveChoiceName = enacted ? $"Civics_TestLaw{i:00}_Choice01" : string.Empty,
                    LocalizedActiveChoiceName = enacted ? $"Enacted Opt {i}" : string.Empty,
                    ActivateFailureFlags = enacted ? "None" : "MustBeAvailable",
                    CancelFailureFlags = enacted ? "None" : string.Empty,
                    IsReversible = true,
                    Choices = new()
                    {
                        new() { ChoiceIndex = 0, Name = $"Civics_TestLaw{i:00}_Choice01", LocalizedName = $"Enacted Opt {i}", ShiftAxis = "Economic", LocalizedShiftAxis = "Economic", ShiftDelta = 2, EffectLines = new() { "+5% Money on each City (Generations of merchants praised the steady hand of commerce across the realm.)" } },
                        new() { ChoiceIndex = 1, Name = $"Civics_TestLaw{i:00}_Choice02", LocalizedName = $"Alt Opt {i}", ShiftAxis = "Economic", LocalizedShiftAxis = "Economic", ShiftDelta = -2, EffectLines = new() { "A long ceremonial narrative explaining ancestral ideals without any numeric or mechanical modifier." } }
                    }
                });
            }

            string panel = EnginePanelInspector.InspectPanel(view, "civics", null);
            Assert(panel.Contains("Civics_Economy01", StringComparison.Ordinal) &&
                   panel.Contains("Civics_TestLaw28", StringComparison.Ordinal) &&
                   panel.Contains("[Ideology: Order +3]", StringComparison.Ordinal) &&
                   panel.Contains("`1240` Inf", StringComparison.Ordinal) &&
                   panel.Contains("`1520` Inf", StringComparison.Ordinal) &&
                   panel.Contains("+10 Stability on Territories", StringComparison.Ordinal) &&
                   panel.Contains("+5% Money on each City", StringComparison.Ordinal) &&
                   !panel.Contains("A grand colonial charter", StringComparison.Ordinal) &&
                   !panel.Contains("Generations of merchants praised", StringComparison.Ordinal) &&
                   !panel.Contains("Pure flavor prose describing", StringComparison.Ordinal) &&
                   !panel.Contains("A long ceremonial narrative", StringComparison.Ordinal) &&
                   panel.Length < 18000,
                $"Civics panel must strip flavor lore while keeping all civic IDs/choices/costs/effects compact (len={panel.Length}):\n{panel}");

            // Single-civic drill-down remains functional
            string single = EnginePanelInspector.InspectPanel(view, "civics", "Civics_Society02");
            Assert(single.Contains("Civics_Society02", StringComparison.Ordinal) &&
                   single.Contains("+10 Stability on Territories", StringComparison.Ordinal) &&
                   !single.Contains("Civics_TestLaw28", StringComparison.Ordinal),
                $"Single civic filter failed:\n{single}");
        });

        run("DeepR8D-4: Ideology 4x5 matrix compacts inactive bands to a crisp 1-line summary while keeping live active value, band, ActiveBonus, and threshold deltas", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.6.17";
            var cc = view.CultureAndCivics;
            cc.AxesUnlocked = true;
            cc.CombinationUnlocked = true;
            cc.ActiveCombination = "IdeologicalCombination_SocialistNationalistAnarchistConservative";

            static IdeologicalAxisDto MakeAxis(string name, string loc, int val, string orient, int secIdx, string left, string mid, string right, string key) => new()
            {
                AxisName = name, LocalizedAxisName = loc, Value = val, OrientationName = orient, SectionIndex = secIdx, IsActive = true,
                Sections = new()
                {
                    new() { Orientation = left, SectionIndex = 0, Minimum = -10, Maximum = -7, PublicDescriptors = new() { $"Effect_EmpireBonus_Ideology_{key}_Left02" } },
                    new() { Orientation = left, SectionIndex = 1, Minimum = -6, Maximum = -3, PublicDescriptors = new() { $"Effect_EmpireBonus_Ideology_{key}_Left01" } },
                    new() { Orientation = mid, SectionIndex = 0, Minimum = -2, Maximum = 2, PublicDescriptors = new() { $"Effect_EmpireBonus_Ideology_{key}_Middle01" } },
                    new() { Orientation = right, SectionIndex = 0, Minimum = 3, Maximum = 6, PublicDescriptors = new() { $"Effect_EmpireBonus_Ideology_{key}_Right01" } },
                    new() { Orientation = right, SectionIndex = 1, Minimum = 7, Maximum = 10, PublicDescriptors = new() { $"Effect_EmpireBonus_Ideology_{key}_Right02" } }
                }
            };

            cc.IdeologicalAxes = new()
            {
                MakeAxis("IdeologicalAxis_Economic", "Economic", 1, "Regulationism", 0, "Collectivism", "Regulationism", "Liberalism", "Economic"),
                MakeAxis("IdeologicalAxis_Geopolitic", "Geopolitical", -4, "Nationalism", 1, "Nationalism", "Sovereignism", "Internationalism", "Geopolitic"),
                MakeAxis("IdeologicalAxis_Order", "Order", 4, "Authoritarianism", 0, "Anarchist", "Republican", "Authoritarianism", "Order"),
                MakeAxis("IdeologicalAxis_Social", "Social", -4, "Conservative", 1, "Conservative", "Moderate", "Progressive", "Social")
            };

            string summary = LiveSocietyReadout.Summary(cc, detailed: true);
            string[] lines = summary.Split('\n');
            Assert(lines.Length == 5, // 1 combination line + 4 single-line axes (NOT 9 lines with multi-line Scale dumps!)
                $"Expected 5 crisp lines (combination + 4 compact axes), got {lines.Length}:\n{summary}");
            Assert(!summary.Contains("\n  Scale ", StringComparison.Ordinal) &&
                   summary.Contains("Economic value=1, orientation=Regulationism [-2..+2] | ActiveBonus=", StringComparison.Ordinal) &&
                   summary.Contains("lower at -3 (-4), higher at 3 (+2) | Inactive bands: Collectivism [-10..-7], Collectivism [-6..-3], Liberalism [+3..+6], Liberalism [+7..+10]", StringComparison.Ordinal) &&
                   !summary.Contains("Effect_EmpireBonus_Ideology_Economic_Left02", StringComparison.Ordinal) &&
                   !summary.Contains("Effect_EmpireBonus_Ideology_Economic_Right02", StringComparison.Ordinal),
                $"Ideology 4x5 compaction mismatch:\n{summary}");
        });

        run("DeepR8D-5: WarScore breakdown removes fabricated battles/outposts parenthetical, cross-references bilateral active Demands with FoW territory safety, and separates 0 vs unitemized vs unknown", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.6.17";
            view.Meta.EmpireIndex = 1;
            view.Meta.Turn = 356;
            view.Meta.GameId = "g-r8d-ws";
            view.Meta.LoadId = "l-r8d-ws";
            view.Meta.KnownFameStandings = new()
            {
                new() { EmpireIndex = 0, IsAlive = true },
                new() { EmpireIndex = 1, IsSelf = true, IsAlive = true },
                new() { EmpireIndex = 2, IsAlive = true },
                new() { EmpireIndex = 3, IsAlive = true }
            };
            view.Map.ExploredTerritories = new()
            {
                new() { TerritoryIndex = 12, Name = "Babylon", OwnerEmpireIndex = 2 }
            };
            var relE2 = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2, OtherEmpireName = "Brazilians", OtherIsAlive = true, IsFullyKnown = true,
                DiplomaticState = "War", IsAtWar = true, WarScoreStatus = "Direct",
                MyCurrentWarScoreExact = 12.5m, TheirCurrentWarScoreExact = 0m
            };
            view.Diplomacy.GrievanceViewerEmpireIndex = 1;
            view.Diplomacy.MajorRelations = new() { relE2 };
            view.Diplomacy.Demands = new()
            {
                new()
                {
                    Index = 0, InitiatorEmpireIndex = 1, TargetEmpireIndex = 2,
                    GrievanceType = "StoleMyPopulation", Status = "Valid",
                    TargetGainType = "Money", MoneyValue = 3000f, MoneyValueExact = 3000m,
                    WarScoreCost = 10f, WarScoreCostExact = 10m, GrievanceCount = 1, TurnCreated = 350
                },
                // Third-party demand that must NEVER leak into E1 vs E2
                new()
                {
                    Index = 9, InitiatorEmpireIndex = 0, TargetEmpireIndex = 3,
                    GrievanceType = "SecretThirdPartyClaim", Status = "Valid",
                    TargetGainType = "Money", MoneyValue = 9999f, MoneyValueExact = 9999m
                }
            };

            var detail = new DiplomaticDetailResponse
            {
                SandboxFrame = 910,
                MyWarScore = new WarScoreSideBreakdownDto
                {
                    EmpireIndex = 1, OpponentEmpireIndex = 2, TotalWarScoreExact = 12.5m,
                    FromDemandsExact = 10m, DemandsCount = 1, WarScoreGlobalMultiplierExact = 1.25m
                },
                TheirWarScore = new WarScoreSideBreakdownDto
                {
                    EmpireIndex = 2, OpponentEmpireIndex = 1, TotalWarScoreExact = 0m,
                    WarScoreGlobalMultiplierExact = 1m
                }
            };

            string panel = WarDiplomacyDetailPanels.FormatWarScoreBreakdownPanel(view, relE2, detail);
            Assert(panel.Contains("Ongoing Demands: `10` (`1` demand(s): [Demand#0 `StoleMyPopulation` — Gain=`Money`, Money=`3000`, WarScoreCost=`10`])", StringComparison.Ordinal) &&
                   !panel.Contains("SecretThirdPartyClaim", StringComparison.Ordinal) &&
                   panel.Contains("all engine-reported buckets are `0` (Ongoing Demands=`0` [`0` demand(s)], Captured Enemy City Territories=`0` [`0` territory(ies)], Previous White Peace=`0`)", StringComparison.Ordinal) &&
                   !panel.Contains("battles", StringComparison.OrdinalIgnoreCase) &&
                   !panel.Contains("occupied outposts", StringComparison.OrdinalIgnoreCase),
                $"WarScore panel must name contributing demand and report strictly engine-observed buckets:\n{panel}");

            // Territory demand FoW test: explored Terr#12 named, unexplored Terr#99 masked as "Territory unverified"
            view.Diplomacy.Demands = new()
            {
                new() { Index = 2, InitiatorEmpireIndex = 1, TargetEmpireIndex = 2, GrievanceType = "Oppressors", Status = "Valid", TargetGainType = "Territory", TargetTerritoryIndex = 12, GrievanceCount = 1 },
                new() { Index = 3, InitiatorEmpireIndex = 1, TargetEmpireIndex = 2, GrievanceType = "Oppressors", Status = "Valid", TargetGainType = "Territory", TargetTerritoryIndex = 99, GrievanceCount = 1 }
            };
            detail.MyWarScore.FromDemandsExact = 20m;
            detail.MyWarScore.DemandsCount = 2;
            string terrPanel = WarDiplomacyDetailPanels.FormatWarScoreBreakdownPanel(view, relE2, detail);
            Assert(terrPanel.Contains("Terr=#12 \"Babylon\"", StringComparison.Ordinal) &&
                   terrPanel.Contains("Territory unverified", StringComparison.Ordinal) &&
                   !terrPanel.Contains("Terr=#99", StringComparison.Ordinal),
                $"WarScore territory demand cross-reference must enforce FoW masking:\n{terrPanel}");

            // Unitemized non-zero total vs null unknown total remain clearly distinct from 0
            string unitemizedPanel = WarDiplomacyDetailPanels.FormatWarScoreBreakdownPanel(view, relE2, new DiplomaticDetailResponse
            {
                SandboxFrame = 911,
                MyWarScore = new WarScoreSideBreakdownDto { EmpireIndex = 1, OpponentEmpireIndex = 2, TotalWarScoreExact = 15m },
                TheirWarScore = new WarScoreSideBreakdownDto { EmpireIndex = 2, OpponentEmpireIndex = 1, TotalWarScoreExact = null }
            });
            Assert(unitemizedPanel.Contains("total not itemized by RequestWarScoreBreakdown", StringComparison.Ordinal) &&
                   unitemizedPanel.Contains("- Total War Score: `unknown`", StringComparison.Ordinal) &&
                   unitemizedPanel.Contains("- Breakdown components: none (> 0)", StringComparison.Ordinal),
                $"WarScore panel must distinguish unitemized non-zero vs unknown vs 0:\n{unitemizedPanel}");
        });

        run("DeepR8D-6: Source contracts verify zero LocalEmpire/EffectMapper, includeFlavorLore:false compaction, no fabricated warscore buckets, and strict file line caps", () =>
        {
            string warDetails = V065Code("src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs");
            string warPanels = V065Code("src/HumankindArena.CliHost/Panels/WarDiplomacyDetailPanels.cs");
            string dipCompact = V065Code("src/HumankindArena.CliHost/Panels/DiplomacyPanel.Compact.cs");
            string socReadout = V065Code("src/HumankindArena.CliHost/Panels/LiveSocietyReadout.cs");
            string relCiv = V065Code("src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.cs");

            Assert(!warDetails.Contains("LocalEmpire", StringComparison.Ordinal) &&
                   !warDetails.Contains("EffectMapper", StringComparison.Ordinal) &&
                   warDetails.Contains("req.Moral", StringComparison.Ordinal) &&
                   warDetails.Contains("req.MoralAtWarStart", StringComparison.Ordinal) &&
                   warDetails.Contains("req.FromDemands", StringComparison.Ordinal) &&
                   warDetails.Contains("req.DemandsCount", StringComparison.Ordinal) &&
                   warDetails.Contains("req.FromCapturedEnemyCities", StringComparison.Ordinal) &&
                   warDetails.Contains("req.NumberOfCapturedEnemyCities", StringComparison.Ordinal) &&
                   warDetails.Contains("req.FromPreviousWhitePeace", StringComparison.Ordinal) &&
                   warDetails.Contains("req.WarScoreGlobalMultiplier", StringComparison.Ordinal),
                "WarDiplomacyDetails.cs must forward all 8 RequestWarScoreBreakdown fields with zero LocalEmpire/EffectMapper.");

            Assert(!warPanels.Contains("battles, captured city territories, occupied outposts", StringComparison.Ordinal) &&
                   warPanels.Contains("FormatOngoingDemandsDetail", StringComparison.Ordinal),
                "WarDiplomacyDetailPanels.cs must remove hardcoded battle/outpost guess and cross-reference bilateral demands.");

            Assert(dipCompact.Contains("includeFlavorLore: false", StringComparison.Ordinal) &&
                   socReadout.Contains("includeFlavorLore: false", StringComparison.Ordinal) &&
                   relCiv.Contains("includeFlavorLore: false", StringComparison.Ordinal),
                "Diplomacy, Ideology, and Civics renderers must pass includeFlavorLore: false.");

            foreach (var (relPath, cap) in new[]
            {
                ("src/HumankindArena.CliHost/Panels/DiplomacyPanel.Compact.cs", 980),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", 980),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Minor.cs", 975),
                ("src/HumankindArena.CliHost/Panels/LiveSocietyReadout.cs", 980),
                ("src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.cs", 980),
                ("src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs", 980),
                ("src/HumankindArena.CliHost/Panels/WarDiplomacyDetailPanels.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound08DDiplomacyCivicsWarScoreTests.cs", 980)
            })
            {
                Assert(V065FileExists(relPath), $"Missing Round 8D file: {relPath}");
                int lines = V065LineCount(relPath);
                Assert(lines > 0 && lines <= cap, $"Round 8D file {relPath} exceeds line cap {cap} ({lines} lines).");
            }
        });
    }
}
