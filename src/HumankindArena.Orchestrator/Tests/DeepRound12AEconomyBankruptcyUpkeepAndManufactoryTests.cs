using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound12AEconomyBankruptcyUpkeepAndManufactoryTests
{
    public static void Run(Action<string, Action> runTest)
    {
        runTest("Economic11: negative balance, bankruptcy notices, and current city effects are independent", () =>
        {
            var v=MakeBaseView(); v.Meta.BridgeVersion="0.6.19";
            var e=v.Economy;
            Assert(!e.ConsecutiveTurnsInMoneyDeficit.HasValue,"Missing historical counter became zero.");
            e.ConsecutiveTurnsInMoneyDeficit=73; // Replay an older .19 sample.
            e.MoneyStock=-10f; e.MoneyStockExact=-10m;
            e.MoneyNet=-20f; e.MoneyNetExact=-20m;
            e.UnitCollectionUpkeepExact=-5m;
            string Panel()=>EnginePanelInspector.InspectPanel(v,"economy",null);
            string p=Panel();
            Assert(p.Contains("Negative stock now") && !p.Contains("BANKRUPT") &&
                !p.Contains("ConsecutiveBankruptTurns") && !p.Contains("ProjectedNextTurnStock") &&
                !p.Contains("DeficitToBreakEven") && !p.Contains("require positive treasury"),
                "Negative stock was turned into a prediction or an unconditional restriction.");
            e.MoneyStock=1f; e.MoneyStockExact=1m; e.MoneyNet=1f; e.MoneyNetExact=1m;
            e.ConsecutiveTurnsInMoneyDeficit=null;
            var city=new SettlementCompleteState{SettlementGuid=939,Status="City",StabilityBreakdown=[
                new(){Label="Localized",DescriptorName=TreasuryReading.Effect,GainExact=-3.0625m},
                new(){Label=TreasuryReading.Effect,DescriptorName="Another",GainExact=-902m}
            ]};
            v.Settlements=[city];
            p=Panel();
            Assert(p.Contains("#939 -3.0625") && !p.Contains("#939 -902") && !p.Contains("Negative stock now"),
                "A recovered treasury hid the actual modifier or admitted a misleading label.");
            city.CityFlags="Captured, Capital";
            Assert(!Panel().Contains("#939 -3.0625"),"A captured city's modifier was attributed to this player.");
            var n=new TurnNotificationDto {NotificationId=2,Category="BankrupcyStarted",
                DataType="BankrupcyStartedNotificationData",ViewerEmpireIndex=1,ObservedAtTurn=356,
                FirstSeenTurn=340,IsNewThisTurn=false,PayloadComplete=true};
            v.EventsAndNotifications.RecentNotifications=[n];
            p=Panel();
            Assert(p.Contains("Received BankrupcyStarted notice") && !p.Contains("BANKRUPT") &&
                !p.Contains("T340"),"A received notice became a dated current penalty.");
            n.ViewerEmpireIndex=0;
            Assert(!Panel().Contains("BankrupcyStarted"),"Other viewer's warning.");
            n.ViewerEmpireIndex=1; n.ObservedAtTurn=354;
            Assert(!Panel().Contains("BankrupcyStarted"),"Stale alert.");
        });

        runTest("Economic11: signed player treasury fields never assign anonymous costs or infer a tribute percentage", () =>
        {
            var v=MakeBaseView();v.Meta.BridgeVersion="0.6.19";
            var e=v.Economy;
            e.TradeUpkeepExact=14m; e.UnitCollectionUpkeepExact=-14m;
            e.MoneyBreakdown=[
                new(){Label="Settlement",SourceType="Settlement",Operation="Add",GainExact=90m},
                new(){Label="Tag_Empire_Major",DescriptorName="Tag_Empire_Major",Operation="Add",GainExact=-14m},
                new(){Label="Tag_Empire_Major",DescriptorName="Tag_Empire_Major",Operation="Sub",GainExact=-28.005m},
                new(){DescriptorName="Effect_Vassal_Tribute",SourceType="MajorEmpire",Operation="Percent",GainExact=-3.0625m},
                new(){Label="HiddenZero",DescriptorName="Masked",SourceType="MajorEmpire",Operation="Add",GainExact=0m}
            ];
            string Panel()=>EnginePanelInspector.InspectPanel(v,"economy",null);
            string p=Panel();
            Assert(!p.Contains("(StandingArmyUpkeep)") && !p.Contains("(ForeignTradeUpkeep)") &&
                !p.Contains("(StandingArmy+TradeUpkeep)") && !p.Contains("UnitemizedDifference") &&
                p.Contains("Tag_Empire_Major [Add]") && !p.Contains("HiddenZero") &&
                p.Contains("Operation=Percent | MoneyNet contribution=-3.0625/t") &&
                p.Split("Effect_Vassal_Tribute").Length==2 && !p.Contains("-3.0625%"),
                "Amount proximity, scaling or repeated tribute in the ledger.");
            var tribute=e.MoneyBreakdown[3];tribute.Operation="Add";tribute.GainExact=1.001m;
            Assert(Panel().Contains("Operation=Add | MoneyNet contribution=+1.001/t"),"Positive contribution lost.");
            tribute.GainExact=null;
            Assert(Panel().Contains("MoneyNet contribution=unknown"),"Unknown modifier became zero.");
            tribute.GainExact=0m;
            Assert(!Panel().Contains("Effect_Vassal_Tribute"),"A zero descriptor hidden by the UI was exposed.");
            e.UnitCollectionUpkeepExact=5m;
            Assert(TreasuryReading.UnitExpense(v)=="+5.0","A signed upkeep reading was forced negative.");
        });

        runTest("DeepR12A-1: Seat 0 bankruptcy readout matches localized DescriptorName/Label with exact GainExact, ProjectedNextTurnStock, DeficitToBreakEven, negative-stock buyout note, and #939 -127 compatibility", () =>
        {
            var view = MakeBaseView(empireIndex: 0, turn: 356);
            view.Economy.MoneyStock = -14250.5f;
            view.Economy.MoneyStockExact = -14250.5m;
            view.Economy.MoneyNet = -2840.25f;
            view.Economy.MoneyNetExact = -2840.25m;
            view.Economy.UnitCollectionUpkeep = 6500f;
            view.Economy.UnitCollectionUpkeepExact = 6500m;
            view.Economy.ConsecutiveTurnsInMoneyDeficit = 61;
            view.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 818UL,
                    Name = "Aššur",
                    Status = "City",
                    StabilityBreakdown = new List<PropertyBreakdownLineDto>
                    {
                        new()
                        {
                            Label = "Bankruptcy Penalty",
                            DescriptorName = TreasuryReading.Effect,
                            Gain = -61f,
                            GainExact = -61m
                        }
                    },
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new() { Category = "Unit", IsAvailable = true },
                        new() { Category = "Unit", IsAvailable = false }
                    }
                },
                new()
                {
                    SettlementGuid = 919UL,
                    Name = "Nineveh",
                    Status = "City",
                    StabilityBreakdown = new List<PropertyBreakdownLineDto>
                    {
                        new()
                        {
                            Label = $"Bankruptcy ({TreasuryReading.Effect})",
                            DescriptorName = null,
                            Gain = -61.5f,
                            GainExact = -61.25m
                        }
                    }
                },
                new()
                {
                    SettlementGuid = 939UL,
                    Name = null,
                    Status = "City",
                    StabilityBreakdown = new List<PropertyBreakdownLineDto>
                    {
                        new()
                        {
                            Label = TreasuryReading.Effect,
                            Gain = -127f
                        }
                    }
                },
                new()
                {
                    SettlementGuid = 950UL,
                    Name = "Babylon",
                    Status = "City",
                    StabilityBreakdown = new List<PropertyBreakdownLineDto>
                    {
                        new()
                        {
                            Label = "Bankruptcy Penalty",
                            DescriptorName = TreasuryReading.Effect,
                            Gain = null,
                            GainExact = null
                        }
                    }
                },
                new()
                {
                    SettlementGuid = 999UL,
                    Name = "OutpostIgnored",
                    Status = "Outpost",
                    StabilityBreakdown = new List<PropertyBreakdownLineDto>
                    {
                        new() { DescriptorName = TreasuryReading.Effect, Gain = -50f, GainExact = -50m }
                    }
                }
            };

            string explain = TreasuryReading.Explain(view);
            string ecoPanel = EnginePanelInspector.InspectPanel(view, "economy", null);

            Assert(TreasuryReading.Badge(view.Economy).Contains("[**BANKRUPT**]", StringComparison.Ordinal) &&
                   ecoPanel.Contains("[**BANKRUPT**]", StringComparison.Ordinal) &&
                   ecoPanel.Contains("ConsecutiveBankruptTurns=`61`", StringComparison.Ordinal) &&
                   ecoPanel.Contains("State=`BANKRUPT`", StringComparison.Ordinal) &&
                   !ecoPanel.Contains("DeficitTurns=", StringComparison.Ordinal),
                $"Economy panel must preserve BANKRUPT badge, ConsecutiveBankruptTurns, and State=`BANKRUPT`:\n{ecoPanel}");

            Assert(explain.Contains("Money now -14250.5", StringComparison.Ordinal) &&
                   explain.Contains("ProjectedNextTurnStock=-17090.75", StringComparison.Ordinal) &&
                   explain.Contains("DeficitToBreakEven=+2840.25/t", StringComparison.Ordinal) &&
                   explain.Contains("Aššur #818 -61", StringComparison.Ordinal) &&
                   explain.Contains("Nineveh #919 -61.25", StringComparison.Ordinal) &&
                   explain.Contains("#939 -127", StringComparison.Ordinal) &&
                   explain.Contains("Babylon #950 unknown", StringComparison.Ordinal) &&
                   !explain.Contains("OutpostIgnored", StringComparison.Ordinal) &&
                   !explain.Contains("#999", StringComparison.Ordinal) &&
                   explain.Contains("1 available out of 2", StringComparison.Ordinal) &&
                   explain.Contains("While MoneyStock < 0, Money buyouts and other positive-money actions require positive treasury; Influence, Population, and Production orders remain separate.", StringComparison.Ordinal),
                $"Bankruptcy Explain must surface exact localized city penalties, projected stock, break-even deficit, and negative-stock note:\n{explain}");

            // Recovered positive treasury with positive net keeps prior city breakdown entries, omits DeficitToBreakEven and negative-stock buyout note.
            view.Economy.MoneyStock = 10000f;
            view.Economy.MoneyStockExact = 10000m;
            view.Economy.MoneyNet = 500f;
            view.Economy.MoneyNetExact = 500m;
            string recovered = TreasuryReading.Explain(view);
            Assert(!TreasuryReading.Badge(view.Economy).Contains("BANKRUPT", StringComparison.Ordinal) &&
                   recovered.Contains("Money now 10000", StringComparison.Ordinal) &&
                   recovered.Contains("ProjectedNextTurnStock=10500.0", StringComparison.Ordinal) &&
                   !recovered.Contains("DeficitToBreakEven=", StringComparison.Ordinal) &&
                   !recovered.Contains("While MoneyStock < 0", StringComparison.Ordinal) &&
                   recovered.Contains("Aššur #818 -61", StringComparison.Ordinal) &&
                   recovered.Contains("#939 -127", StringComparison.Ordinal),
                $"Cash-recovered bankruptcy readout mismatch:\n{recovered}");

            // Unknown money stock with negative net stays honest: ProjectedNextTurnStock=unknown, DeficitToBreakEven shown, no negative-stock buyout claim.
            view.Economy.MoneyStock = null;
            view.Economy.MoneyStockExact = null;
            view.Economy.MoneyNet = -125.5f;
            view.Economy.MoneyNetExact = -125.5m;
            string unknownStock = TreasuryReading.Explain(view);
            Assert(unknownStock.Contains("State=`Unknown`", StringComparison.Ordinal) &&
                   unknownStock.Contains("ProjectedNextTurnStock=unknown", StringComparison.Ordinal) &&
                   unknownStock.Contains("DeficitToBreakEven=+125.5/t", StringComparison.Ordinal) &&
                   !unknownStock.Contains("While MoneyStock < 0", StringComparison.Ordinal),
                $"Unknown MoneyStock with negative MoneyNet must stay fail-closed:\n{unknownStock}");
        });

        runTest("DeepR12A-2: FormatTopMilitaryUpkeepRollup ranks top 6 own armies and squadrons with exact sum, +N more, zero/null omission, and strict seat isolation", () =>
        {
            var view = MakeBaseView(empireIndex: 0, turn: 356);
            view.Economy.MoneyStock = -5000f;
            view.Economy.MoneyStockExact = -5000m;
            view.Economy.MoneyNet = -1800f;
            view.Economy.MoneyNetExact = -1800m;
            view.Economy.UnitCollectionUpkeep = 3655.5f;
            view.Economy.UnitCollectionUpkeepExact = 3655.5m;
            view.Economy.ConsecutiveTurnsInMoneyDeficit = 4;

            view.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 33417UL, OwnerEmpireIndex = 0, Column = 73, Row = 8, UnitsTotalCount = 8, Upkeep = 1080f, UpkeepExact = 1080m },
                new() { ArmyGuid = 33418UL, OwnerEmpireIndex = 0, Column = 70, Row = 12, UnitsTotalCount = 6, Upkeep = 720f, UpkeepExact = 720.5m },
                new() { ArmyGuid = 33419UL, OwnerEmpireIndex = 0, Column = 61, Row = 4, UnitsTotalCount = -1, Units = new List<UnitCompleteState> { new(), new(), new(), new() }, Upkeep = 400f, UpkeepExact = 400m },
                new() { ArmyGuid = 33420UL, OwnerEmpireIndex = 0, Column = 52, Row = 9, UnitsTotalCount = 2, Upkeep = 150f, UpkeepExact = 150m },
                new() { ArmyGuid = 33421UL, OwnerEmpireIndex = 0, Column = 40, Row = 2, UnitsTotalCount = 1, Upkeep = 60f, UpkeepExact = 60m },
                // Zero & null upkeep own armies must be omitted (never counted as positive upkeep).
                new() { ArmyGuid = 33422UL, OwnerEmpireIndex = 0, Column = 10, Row = 10, UnitsTotalCount = 1, Upkeep = 0f, UpkeepExact = 0m },
                new() { ArmyGuid = 33423UL, OwnerEmpireIndex = 0, Column = 11, Row = 11, UnitsTotalCount = 1, Upkeep = null, UpkeepExact = null },
                // Spoofed foreign army in OwnArmies MUST be strictly excluded by seat isolation!
                new() { ArmyGuid = 99901UL, OwnerEmpireIndex = 1, Column = 99, Row = 99, UnitsTotalCount = 8, Upkeep = 9999f, UpkeepExact = 9999m }
            };

            view.Military.OwnSquadrons = new List<SquadronCompleteState>
            {
                new() { SquadronGuid = 44001UL, OwnerEmpireIndex = 0, Column = 12, Row = 5, UnitCount = 4, Upkeep = 840f, UpkeepExact = 840m },
                new() { SquadronGuid = 44002UL, OwnerEmpireIndex = 0, Column = 15, Row = 7, UnitCount = 2, Upkeep = 315f, UpkeepExact = 315m },
                new() { SquadronGuid = 44003UL, OwnerEmpireIndex = 0, Column = 19, Row = 3, UnitCount = 1, Upkeep = 90f, UpkeepExact = 90m },
                // Spoofed foreign squadron in OwnSquadrons MUST be strictly excluded by seat isolation!
                new() { SquadronGuid = 99902UL, OwnerEmpireIndex = 2, Column = 88, Row = 88, UnitCount = 4, Upkeep = 8888f, UpkeepExact = 8888m }
            };

            // Own positive sum = 1080 + 720.5 + 400 + 150 + 60 + 840 + 315 + 90 = 3655.5 across 5 armies / 3 squadrons.
            string rollup = TreasuryReading.FormatTopMilitaryUpkeepRollup(view);
            Assert(rollup.StartsWith("- **Top Military Upkeep** (live own rosters sum=`-3655.5/t` across 5 armies/3 squadrons): ", StringComparison.Ordinal) &&
                   rollup.Contains("armyId=33417 (8u @ (73,8): -1080/t)", StringComparison.Ordinal) &&
                   rollup.Contains("squadronId=44001 (4u @ (12,5): -840/t)", StringComparison.Ordinal) &&
                   rollup.Contains("armyId=33418 (6u @ (70,12): -720.5/t)", StringComparison.Ordinal) &&
                   rollup.Contains("armyId=33419 (4u @ (61,4): -400/t)", StringComparison.Ordinal) &&
                   rollup.Contains("squadronId=44002 (2u @ (15,7): -315/t)", StringComparison.Ordinal) &&
                   rollup.Contains("armyId=33420 (2u @ (52,9): -150/t)", StringComparison.Ordinal) &&
                   rollup.EndsWith(", +2 more", StringComparison.Ordinal) &&
                   !rollup.Contains("33421", StringComparison.Ordinal) &&
                   !rollup.Contains("44003", StringComparison.Ordinal) &&
                   !rollup.Contains("33422", StringComparison.Ordinal) &&
                   !rollup.Contains("33423", StringComparison.Ordinal) &&
                   !rollup.Contains("99901", StringComparison.Ordinal) &&
                   !rollup.Contains("99902", StringComparison.Ordinal) &&
                   !rollup.Contains("9999", StringComparison.Ordinal) &&
                   !rollup.Contains("8888", StringComparison.Ordinal),
                $"Top military upkeep rollup mismatch or seat leak:\n{rollup}");

            int idx1 = rollup.IndexOf("armyId=33417", StringComparison.Ordinal);
            int idx2 = rollup.IndexOf("squadronId=44001", StringComparison.Ordinal);
            int idx3 = rollup.IndexOf("armyId=33418", StringComparison.Ordinal);
            int idx4 = rollup.IndexOf("armyId=33419", StringComparison.Ordinal);
            int idx5 = rollup.IndexOf("squadronId=44002", StringComparison.Ordinal);
            int idx6 = rollup.IndexOf("armyId=33420", StringComparison.Ordinal);
            Assert(idx1 < idx2 && idx2 < idx3 && idx3 < idx4 && idx4 < idx5 && idx5 < idx6,
                $"Top military upkeep formations must be strictly sorted descending by exact upkeep:\n{rollup}");

            string ecoPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            int explainIdx = ecoPanel.IndexOf("Bankruptcy Rule", StringComparison.Ordinal);
            int rollupIdx = ecoPanel.IndexOf("- **Top Military Upkeep**", StringComparison.Ordinal);
            Assert(explainIdx >= 0 && rollupIdx > explainIdx && ecoPanel.Contains(rollup, StringComparison.Ordinal),
                $"Economy panel must emit Top Military Upkeep line right after Bankruptcy Rule:\n{ecoPanel}");

            // Only foreign / zero / null formations -> emit empty string (omit line completely).
            view.Military.OwnArmies.RemoveAll(a => a.OwnerEmpireIndex == 0 && (a.UpkeepExact ?? 0m) > 0m);
            view.Military.OwnSquadrons.RemoveAll(s => s.OwnerEmpireIndex == 0 && (s.UpkeepExact ?? 0m) > 0m);
            Assert(TreasuryReading.FormatTopMilitaryUpkeepRollup(view) == string.Empty &&
                   !EnginePanelInspector.InspectPanel(view, "economy", null).Contains("Top Military Upkeep", StringComparison.Ordinal),
                "Rollup must return empty and stay omitted when viewer has no own positive-upkeep formations.");
        });

        runTest("DeepR12A-3: UnitemizedDifference clarifies Tag_Empire_Major [Sub] vs recorded army+trade upkeep delta with /t while preserving reconciles to MoneyNet", () =>
        {
            var view = MakeBaseView(empireIndex: 0, turn: 356);
            // Settlements=+1000, Recorded ArmyUpkeep=20000, TradeUpkeep=100, Tag_Empire_Major [Sub]=-4200 (gap=+15900/t),
            // Percent=+500, LegacyTrait=+200 -> MoneyNet = 1000 - 4200 + 500 + 200 = -2500.
            // residual = -2500 - (1000 - 20000 - 100) = +16600; explained = 500 + 200 = 700; rem = +15900 == upkeepLineGap.
            view.Economy.MoneyNet = -2500f;
            view.Economy.MoneyNetExact = -2500m;
            view.Economy.UnitCollectionUpkeep = 20000f;
            view.Economy.UnitCollectionUpkeepExact = 20000m;
            view.Economy.TradeUpkeep = 100f;
            view.Economy.TradeUpkeepExact = 100m;
            view.Economy.MoneyBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = 1000f, GainExact = 1000m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Sub", Gain = -4200f, GainExact = -4200m },
                new() { Label = "Effect_EmpireBonus_TradeMoney", DescriptorName = "Effect_EmpireBonus_TradeMoney", SourceType = "MajorEmpire", Operation = "Percent", Gain = 500f, GainExact = 500m },
                new() { Label = "Effect_LegacyTrait_Era3_GhanaEmpire", DescriptorName = "Effect_LegacyTrait_Era3_GhanaEmpire", SourceType = "MajorEmpire", Operation = "Add", Gain = 200f, GainExact = 200m }
            };

            string panelWithOther = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(panelWithOther.Contains("; Tag_Empire_Major [Sub] vs recorded army+trade upkeep delta=`+15900/t`]", StringComparison.Ordinal) &&
                   !panelWithOther.Contains("; upkeep breakdown delta=", StringComparison.Ordinal),
                $"otherLines>0 upkeep gap must use explicit Tag_Empire_Major [Sub] vs recorded army+trade upkeep delta with /t:\n{panelWithOther}");

            // otherLines == 0 branch with the same +15900/t Tag_Empire_Major [Sub] vs recorded upkeep gap.
            view.Economy.MoneyBreakdown.RemoveAt(view.Economy.MoneyBreakdown.Count - 1);
            view.Economy.MoneyNet = -2700f;
            view.Economy.MoneyNetExact = -2700m;
            string panelNoOther = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(panelNoOther.Contains("[Tag_Empire_Major [Sub] vs recorded army+trade upkeep delta=`+15900/t`]", StringComparison.Ordinal) &&
                   !panelNoOther.Contains("[Upkeep breakdown delta=", StringComparison.Ordinal),
                $"otherLines==0 upkeep gap must use consistent Tag_Empire_Major [Sub] vs recorded army+trade upkeep delta with /t:\n{panelNoOther}");

            // When Tag_Empire_Major [Sub] matches recorded army+trade upkeeps, reconciliation remains exact.
            view.Economy.MoneyBreakdown[1].Gain = -20100f;
            view.Economy.MoneyBreakdown[1].GainExact = -20100m;
            view.Economy.MoneyBreakdown.Add(new PropertyBreakdownLineDto
            {
                Label = "Effect_LegacyTrait_Era3_GhanaEmpire",
                DescriptorName = "Effect_LegacyTrait_Era3_GhanaEmpire",
                SourceType = "MajorEmpire",
                Operation = "Add",
                Gain = 200f,
                GainExact = 200m
            });
            view.Economy.MoneyNet = -18400f;
            view.Economy.MoneyNetExact = -18400m;
            string reconciled = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(reconciled.Contains("; reconciles to MoneyNet]", StringComparison.Ordinal) &&
                   !reconciled.Contains("army+trade upkeep delta=", StringComparison.Ordinal),
                $"Matched upkeep breakdown must still emit reconciles to MoneyNet:\n{reconciled}");
        });

        runTest("DeepR12A-4: Salt with IsWondrous==true and null/-1/unmet owner treats manufactory as active/owned, suppresses Required share=50% and ManufactoryTech, and preserves FoW", () =>
        {
            var view = MakeBaseView(empireIndex: 1, turn: 356);
            // Only E0, E1 (self), E2 are known; E3 is unmet!
            view.Meta.KnownFameStandings.RemoveAll(s => s.EmpireIndex == 3);

            var saltNullOwner = new EmpireResourceStateDto
            {
                Name = "Luxury11",
                MapResourceName = "Resource11",
                LocalizedName = "Salt",
                IsStrategic = false,
                HasAppeared = true,
                IsDiscovered = true,
                HaveGodAccess = false,
                IsExtractionUnlocked = true,
                IsResourceUnlocked = true,
                TotalAccessCount = 3f,
                TotalAccessCountExact = 3m,
                ProducedAccessCount = 2m,
                IsWondrous = true,
                WondrousOwnerEmpireIndex = null,
                WondrousDefinitionName = "Extension_Wondrous_Resource11",
                WondrousTechnologyName = "Technology_Era5_Patronage",
                WondrousTechnologyKnown = true,
                WondrousTechnologyResearched = true,
                ResourceDepositSupremacyRatio = 0.5f,
                ResourceDepositSupremacyRatioExact = 0.5m
            };
            var silkNegOwner = new EmpireResourceStateDto
            {
                Name = "Luxury14",
                MapResourceName = "Resource14",
                LocalizedName = "Silk",
                IsStrategic = false,
                HasAppeared = true,
                IsDiscovered = true,
                HaveGodAccess = false,
                IsExtractionUnlocked = true,
                IsResourceUnlocked = true,
                TotalAccessCount = 2f,
                TotalAccessCountExact = 2m,
                ProducedAccessCount = 1m,
                IsWondrous = true,
                WondrousOwnerEmpireIndex = -1,
                WondrousDefinitionName = "Extension_Wondrous_Resource14",
                ResourceDepositSupremacyRatio = 0.5f,
                ResourceDepositSupremacyRatioExact = 0.5m
            };
            var porcelainUnmetOwner = new EmpireResourceStateDto
            {
                Name = "Luxury23",
                MapResourceName = "Resource23",
                LocalizedName = "Porcelain",
                IsStrategic = false,
                HasAppeared = true,
                IsDiscovered = true,
                HaveGodAccess = false,
                IsExtractionUnlocked = true,
                IsResourceUnlocked = true,
                TotalAccessCount = 1f,
                TotalAccessCountExact = 1m,
                ProducedAccessCount = 0m,
                IsWondrous = true,
                WondrousOwnerEmpireIndex = 3,
                WondrousDefinitionName = "Extension_Wondrous_Resource23",
                ResourceDepositSupremacyRatio = 0.5f,
                ResourceDepositSupremacyRatioExact = 0.5m
            };
            var goldSelfOwned = new EmpireResourceStateDto
            {
                Name = "Luxury25",
                MapResourceName = "Resource25",
                LocalizedName = "Gold",
                IsStrategic = false,
                HasAppeared = true,
                IsDiscovered = true,
                HaveGodAccess = false,
                IsExtractionUnlocked = true,
                IsResourceUnlocked = true,
                TotalAccessCount = 4f,
                TotalAccessCountExact = 4m,
                ProducedAccessCount = 4m,
                IsWondrous = true,
                WondrousOwnerEmpireIndex = 1,
                WondrousDefinitionName = "Extension_Wondrous_Resource25",
                ResourceDepositSupremacyRatio = 0.5f,
                ResourceDepositSupremacyRatioExact = 0.5m
            };
            view.Economy.Resources = new List<EmpireResourceStateDto> { saltNullOwner, silkNegOwner, porcelainUnmetOwner, goldSelfOwned };

            string panel = EnginePanelInspector.InspectPanel(view, "economy", null);
            string[] lines = panel.Split('\n');
            string saltLine = lines.Single(l => l.Contains("ResourceId=`Luxury11`", StringComparison.Ordinal));
            string silkLine = lines.Single(l => l.Contains("ResourceId=`Luxury14`", StringComparison.Ordinal));
            string porcLine = lines.Single(l => l.Contains("ResourceId=`Luxury23`", StringComparison.Ordinal));
            string goldLine = lines.Single(l => l.Contains("ResourceId=`Luxury25`", StringComparison.Ordinal));

            Assert(saltLine.Contains("WondrousManufactory=`ACTIVE` (`Extension_Wondrous_Resource11`)", StringComparison.Ordinal) &&
                   saltLine.Contains("| Wondrous, ResourceUnlocked=True", StringComparison.Ordinal) &&
                   !saltLine.Contains("Required share=", StringComparison.Ordinal) &&
                   !saltLine.Contains("ManufactoryTech=", StringComparison.Ordinal) &&
                   !saltLine.Contains("OWNED BY YOU", StringComparison.Ordinal),
                $"Salt with IsWondrous==true and null owner must suppress Required share=50% and phantom tech:\n{saltLine}");
            Assert(silkLine.Contains("WondrousManufactory=`ACTIVE` (`Extension_Wondrous_Resource14`)", StringComparison.Ordinal) &&
                   !silkLine.Contains("Required share=", StringComparison.Ordinal),
                $"Silk with IsWondrous==true and -1 owner must suppress Required share=50%:\n{silkLine}");
            Assert(porcLine.Contains("WondrousManufactory=`ACTIVE` (`Extension_Wondrous_Resource23`)", StringComparison.Ordinal) &&
                   !porcLine.Contains("Required share=", StringComparison.Ordinal) &&
                   !porcLine.Contains("E3", StringComparison.Ordinal),
                $"Porcelain with IsWondrous==true and unmet owner must suppress Required share=50% without leaking E3:\n{porcLine}");
            Assert(goldLine.Contains("WondrousManufactory=`OWNED BY YOU` (`Extension_Wondrous_Resource25`)", StringComparison.Ordinal) &&
                   !goldLine.Contains("Required share=", StringComparison.Ordinal),
                $"Self-owned Gold must preserve OWNED BY YOU and suppress Required share:\n{goldLine}");
        });

        runTest("DeepR12A-5: Unbuilt eligible Ambergris & Weapons emit Wondrous=False (technology and supremacy met, check city and placement) while unmet supremacy, unresearched tech, foreign-owned, and compact mode stay accurate", () =>
        {
            var view = MakeBaseView(empireIndex: 1, turn: 356);
            var ambergris = new EmpireResourceStateDto
            {
                Name = "Luxury26",
                MapResourceName = "Resource26",
                LocalizedName = "Ambergris",
                IsStrategic = false,
                HasAppeared = true,
                IsDiscovered = true,
                HaveGodAccess = false,
                IsExtractionUnlocked = true,
                IsResourceUnlocked = true,
                TotalAccessCount = 4f,
                TotalAccessCountExact = 4m,
                ProducedAccessCount = 4m,
                IsWondrous = false,
                WondrousOwnerEmpireIndex = null,
                HasResourceSupremacy = true,
                WondrousDefinitionName = "Extension_Wondrous_Resource26",
                WondrousTechnologyName = "Technology_Era5_Patronage",
                WondrousTechnologyKnown = true,
                WondrousTechnologyResearched = true,
                ResourceDepositSupremacyRatio = 0.5f,
                ResourceDepositSupremacyRatioExact = 0.5m
            };
            var weapons = new EmpireResourceStateDto
            {
                Name = "Luxury31",
                MapResourceName = "Resource31",
                LocalizedName = "Weapons",
                IsStrategic = false,
                HasAppeared = true,
                IsDiscovered = true,
                HaveGodAccess = false,
                IsExtractionUnlocked = true,
                IsResourceUnlocked = true,
                TotalAccessCount = 5f,
                TotalAccessCountExact = 5m,
                ProducedAccessCount = 5m,
                IsWondrous = false,
                WondrousOwnerEmpireIndex = -1,
                HasResourceSupremacy = true,
                WorldTotalDepositsCount = 0,
                WondrousDefinitionName = "Extension_Wondrous_Resource31",
                WondrousTechnologyName = "Technology_Era5_Patronage",
                WondrousTechnologyKnown = true,
                WondrousTechnologyResearched = true,
                ResourceDepositSupremacyRatio = 0.5f,
                ResourceDepositSupremacyRatioExact = 0.5m
            };
            var saffronUnmet = new EmpireResourceStateDto
            {
                Name = "Luxury19",
                MapResourceName = "Resource07",
                LocalizedName = "Saffron",
                IsStrategic = false,
                HasAppeared = true,
                IsDiscovered = true,
                HaveGodAccess = false,
                IsExtractionUnlocked = true,
                IsResourceUnlocked = true,
                TotalAccessCount = 2f,
                TotalAccessCountExact = 2m,
                ProducedAccessCount = 2m,
                IsWondrous = false,
                WondrousOwnerEmpireIndex = -1,
                HasResourceSupremacy = false,
                WorldTotalDepositsCount = 7,
                WondrousDefinitionName = "Extension_Wondrous_Resource07",
                WondrousTechnologyName = "Technology_Era5_Patronage",
                WondrousTechnologyKnown = true,
                WondrousTechnologyResearched = true,
                ResourceDepositSupremacyRatio = 0.5f,
                ResourceDepositSupremacyRatioExact = 0.5m
            };
            var sageUnresearched = new EmpireResourceStateDto
            {
                Name = "Luxury12",
                MapResourceName = "Resource12",
                LocalizedName = "Sage",
                IsStrategic = false,
                HasAppeared = true,
                IsDiscovered = true,
                HaveGodAccess = false,
                IsExtractionUnlocked = true,
                IsResourceUnlocked = true,
                TotalAccessCount = 3f,
                TotalAccessCountExact = 3m,
                ProducedAccessCount = 3m,
                IsWondrous = false,
                WondrousOwnerEmpireIndex = null,
                HasResourceSupremacy = true,
                WondrousDefinitionName = "Extension_Wondrous_Resource12",
                WondrousTechnologyName = "Technology_Era5_Patronage",
                WondrousTechnologyKnown = true,
                WondrousTechnologyResearched = false,
                ResourceDepositSupremacyRatio = 0.5f,
                ResourceDepositSupremacyRatioExact = 0.5m
            };
            var coffeePeerOwned = new EmpireResourceStateDto
            {
                Name = "Luxury13",
                MapResourceName = "Resource13",
                LocalizedName = "Coffee",
                IsStrategic = false,
                HasAppeared = true,
                IsDiscovered = true,
                HaveGodAccess = false,
                IsExtractionUnlocked = true,
                IsResourceUnlocked = true,
                TotalAccessCount = 1f,
                TotalAccessCountExact = 1m,
                ProducedAccessCount = 0m,
                IsWondrous = false,
                WondrousOwnerEmpireIndex = 2,
                HasResourceSupremacy = true,
                WondrousDefinitionName = "Extension_Wondrous_Resource13",
                WondrousTechnologyResearched = true
            };
            view.Economy.Resources = new List<EmpireResourceStateDto>
            {
                ambergris, weapons, saffronUnmet, sageUnresearched, coffeePeerOwned
            };

            string panel = EnginePanelInspector.InspectPanel(view, "economy", null);
            string[] lines = panel.Split('\n');
            string amberLine = lines.Single(l => l.Contains("ResourceId=`Luxury26`", StringComparison.Ordinal));
            string weaponsLine = lines.Single(l => l.Contains("ResourceId=`Luxury31`", StringComparison.Ordinal));
            string saffronLine = lines.Single(l => l.Contains("ResourceId=`Luxury19`", StringComparison.Ordinal));
            string sageLine = lines.Single(l => l.Contains("ResourceId=`Luxury12`", StringComparison.Ordinal));
            string coffeeLine = lines.Single(l => l.Contains("ResourceId=`Luxury13`", StringComparison.Ordinal));

            Assert(amberLine.Contains("SupremacyMet=`True`", StringComparison.Ordinal) &&
                   amberLine.Contains("researched=True", StringComparison.Ordinal) &&
                   amberLine.Contains("Wondrous=False (technology and supremacy met, check city and placement), ResourceUnlocked=True", StringComparison.Ordinal),
                $"Ambergris with SupremacyMet=True & researched=True & unbuilt must show empire conditions separately from site eligibility:\n{amberLine}");
            Assert(weaponsLine.Contains("Supremacy=`5` (manufactured / no map deposits; supremacy met) | SupremacyMet=`True`", StringComparison.Ordinal) &&
                   weaponsLine.Contains("Required share=50%", StringComparison.Ordinal) &&
                   weaponsLine.Contains("Wondrous=False (technology and supremacy met, check city and placement), ResourceUnlocked=True", StringComparison.Ordinal),
                $"Weapons with SupremacyMet=True & researched=True & unbuilt must preserve Supremacy/Required share and show empire conditions separately from site eligibility:\n{weaponsLine}");
            Assert(saffronLine.Contains("Wondrous=False, ResourceUnlocked=True", StringComparison.Ordinal) &&
                   !saffronLine.Contains("technology and supremacy met", StringComparison.Ordinal),
                $"Unmet supremacy Saffron must keep plain Wondrous=False:\n{saffronLine}");
            Assert(sageLine.Contains("Wondrous=False, ResourceUnlocked=True", StringComparison.Ordinal) &&
                   !sageLine.Contains("technology and supremacy met", StringComparison.Ordinal),
                $"Unresearched Patronage Sage must keep plain Wondrous=False:\n{sageLine}");
            Assert(coffeeLine.Contains("OwnManufactory=False, ResourceUnlocked=True", StringComparison.Ordinal) &&
                   !coffeeLine.Contains("Wondrous=False", StringComparison.Ordinal) &&
                   !coffeeLine.Contains("technology and supremacy met", StringComparison.Ordinal),
                $"Foreign-owned Coffee must keep OwnManufactory=False without Eligible to build:\n{coffeeLine}");

            // Null IsWondrous stays unknown (never coerced to False), while compact mode stays concise.
            ambergris.IsWondrous = null;
            var formatResTag = typeof(EnginePanelInspector).Assembly
                .GetType("HumankindArena.CliHost.V065FollowupRenderFacts", throwOnError: true)!
                .GetMethod("FormatResourceAvailabilityTag", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
            string nullTag = (string)formatResTag.Invoke(null, new object[] { ambergris, false })!;
            string compactTag = (string)formatResTag.Invoke(null, new object[] { ambergris, true })!;
            Assert(nullTag.Contains("Wondrous=unknown", StringComparison.Ordinal) &&
                   !nullTag.Contains("technology and supremacy met", StringComparison.Ordinal) &&
                   !nullTag.Contains("Eligible to build", StringComparison.Ordinal) &&
                   !nullTag.Contains("Wondrous=False", StringComparison.Ordinal) &&
                   !compactTag.Contains("Wondrous=", StringComparison.Ordinal) &&
                   !compactTag.Contains("technology and supremacy met", StringComparison.Ordinal),
                $"Null IsWondrous must preserve unknown and compact mode must stay concise. full='{nullTag}', compact='{compactTag}'");
        });

        runTest("DeepR12A-6: Round 12A source hygiene, seat isolation guard, zero LocalEmpire/EffectMapper, and strict line caps", () =>
        {
            string root = FindRepoRoot();
            string ReadRaw(string relPath) => File.ReadAllText(Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar)));
            string ReadCode(string relPath) => StripCSharpComments(ReadRaw(relPath));

            string treasuryCode = ReadCode("src/HumankindArena.CliHost/Panels/TreasuryReading.cs");
            Assert(treasuryCode.Contains("line.DescriptorName", StringComparison.Ordinal) &&
                   treasuryCode.Contains("OwnerEmpireIndex != viewerSeat", StringComparison.Ordinal) &&
                   treasuryCode.Contains("DeficitToBreakEven=", StringComparison.Ordinal) &&
                   treasuryCode.Contains("ProjectedNextTurnStock=", StringComparison.Ordinal),
                "TreasuryReading.cs must include DescriptorName bankruptcy matching, strict viewerSeat guard, ProjectedNextTurnStock, and DeficitToBreakEven.");

            (string RelPath, int Cap, bool CheckRaw)[] owned =
            {
                ("src/HumankindArena.CliHost/Panels/TreasuryReading.cs", 400, true),
                ("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.cs", 975, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound12AEconomyBankruptcyUpkeepAndManufactoryTests.cs", 980, false)
            };

            foreach (var (relPath, cap, checkRaw) in owned)
            {
                string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Round 12A owned file: {relPath}");
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount > 0 && lineCount <= cap, $"{relPath} has {lineCount} lines (cap {cap}).");
                if (checkRaw)
                {
                    string raw = ReadRaw(relPath);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"{relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }
        });
    }

    private static EmpireCompleteHumanView MakeBaseView(int empireIndex = 1, int turn = 356) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            Turn = turn,
            GameId = "t356-r12a",
            LoadId = "load-r12a",
            BridgeVersion = "0.6.17",
            WorldWidth = 76,
            WorldHeight = 43,
            WorldWrap = true,
            EmpireIndex = empireIndex,
            NumberOfMajorEmpires = 4,
            EmpireName = empireIndex == 0 ? "Assyrians" : "Venetians",
            IsAlive = true,
            FameLeaderboardEnabled = true,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = 0, IsSelf = empireIndex == 0, IsAlive = true },
                new() { EmpireIndex = 1, IsSelf = empireIndex == 1, IsAlive = true },
                new() { EmpireIndex = 2, IsSelf = empireIndex == 2, IsAlive = true },
                new() { EmpireIndex = 3, IsSelf = empireIndex == 3, IsAlive = true }
            }
        },
        Map = new() { HexTilesIncluded = true },
        EraAndCulture = new EraAndCultureState
        {
            CurrentEraIndex = 6,
            CurrentFactionName = empireIndex == 0 ? "Civilization_Era6_Turks" : "Civilization_Era6_Americans",
            CurrentFactionLocalizedName = empireIndex == 0 ? "Turks" : "Americans"
        },
        Economy = new EconomyAndResourcesState
        {
            MoneyStock = 5000f,
            MoneyStockExact = 5000m,
            MoneyNet = 100f,
            MoneyNetExact = 100m,
            InfluenceStock = 500f,
            InfluenceStockExact = 500m,
            InfluenceNet = 50f,
            ResearchNet = 400f,
            CityCap = 10,
            CityCountingTowardCap = 2
        }
    };

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                Directory.Exists(Path.Combine(dir.FullName, "manuals")))
            {
                return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Run unit-test from a build inside its source checkout.");
    }

    private static string StripCSharpComments(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0;
        while (i < source.Length)
        {
            char c = source[i];
            if (c == '@' && i + 1 < source.Length && source[i + 1] == '"')
            {
                sb.Append(c).Append('"');
                i += 2;
                while (i < source.Length)
                {
                    sb.Append(source[i]);
                    if (source[i] == '"')
                    {
                        if (i + 1 < source.Length && source[i + 1] == '"')
                        {
                            sb.Append('"');
                            i += 2;
                            continue;
                        }
                        i++;
                        break;
                    }
                    i++;
                }
                continue;
            }
            if (c == '"' || c == '\'')
            {
                char quote = c;
                sb.Append(c);
                i++;
                while (i < source.Length)
                {
                    sb.Append(source[i]);
                    if (source[i] == '\\' && i + 1 < source.Length)
                    {
                        sb.Append(source[i + 1]);
                        i += 2;
                        continue;
                    }
                    if (source[i] == quote)
                    {
                        i++;
                        break;
                    }
                    i++;
                }
                continue;
            }
            if (c == '/' && i + 1 < source.Length && source[i + 1] == '/')
            {
                i += 2;
                while (i < source.Length && source[i] != '\n') i++;
                continue;
            }
            if (c == '/' && i + 1 < source.Length && source[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                i = Math.Min(source.Length, i + 2);
                continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }
}
