using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPureCity17TestsPart2(Action<string, Action> Run)
    {
        Run("City17. Wonder claim balances, production costs and Fame have independent native sources", () =>
        {
            var v = Batch2BaseView(1);
            var wp = v.WondersAndProjects;
            v.Meta.BridgeVersion = "0.6.17";
            var card = new ArtificialWonderDto { DefinitionName = "Extension_ArtificialWonder_Era3_Example",
                LocalizedName = "Example", Status = "Unclaimed", EraIndex = 3 };
            wp.ArtificialWonders = new() { card };
            wp.ClaimInfluenceExact = 1000.001m;
            v.Economy.InfluenceStock = 1000f;
            v.Economy.InfluenceStockExact = 1000m;
            string Read() => EnginePanelInspector.InspectPanel(v, "wonders", null);
            var unaffordable = Read();
            Assert(unaffordable.Contains("threshold 1000.001") && unaffordable.Contains("stock below this threshold") &&
                !unaffordable.Contains("5600") && !unaffordable.Contains("+100` Fame") &&
                OfficialEnglishLocalization.ResolveWonderIndustryCost(card).Cost == null &&
                EnginePanelInspector.ResolveWonderFameValue(card) == null,
                "A missing wonder amount was inferred from an era or a near-balance was sufficient.");
            v.Economy.InfluenceStockExact = wp.ClaimInfluenceExact;
            v.Economy.InfluenceStock = (float?)wp.ClaimInfluenceExact;
            card.EngineProductionCostExact = 1000000.001m;
            card.IsEngineProductionCostExact = true;
            card.FameOnFirstCompletion = 0;
            var sufficient = Read();
            Assert(sufficient.Contains("stock covers this threshold") && sufficient.Contains("Cost=`1000000.001` Ind") &&
                sufficient.Contains("`+0` Fame"), "Measured zero or precise wonder price lost.");
            wp.ClaimInfluenceExact = null;
            wp.WonderClaimInfluenceThreshold = null;
            card.EngineProductionCostExact = 0m;
            var missing = Read();
            Assert(missing.Contains("Influence comparison unavailable") && missing.Contains("Cost=`0` Ind") &&
                !missing.Contains("stock covers this threshold"), "Unknown eligibility appeared affordable.");
        });

        Run("City17. Live rules take precedence over archived placement, status and deposit advice", () =>
        {
            var v = Batch2BaseView(1);
            var district = new ArtificialWonderDto { DefinitionName = "Extension_ArtificialWonder_Era1_ColossusOfRhodes",
                PlacementRulesKnown = false, RequiresCoastalWater = true, TerrainRequirementSummary = "stale coast" };
            Assert(OfficialEnglishLocalization.ResolveWonderPlacementHint(district) == "Placement requirements unavailable" &&
                EnginePanelInspector.FormatWonderPlacementTag(district) == "Placement requirements unavailable",
                "The definition name turned an unavailable placement rule into a guessed coast.");
            district.PlacementRulesKnown = true;
            district.Prerequisites = new() { Terrain = "Forbidden", TerrainTypes = new[] { "CoastalWater" } };
            string hint = ActionAvailabilityEvaluator.FormatWonderEngineRequirements(district);
            Assert(hint.Contains("Terrain=Forbidden [CoastalWater]") && !hint.Contains("stale") && !hint.Contains("Water/Lake"),
                "The old coastal flag overrode a native prohibition.");
            var row = new DepositDevelopmentOptionDto { CanDevelopNow = true, BlockReason = "obsolete",
                RecommendedAction = "old command", CanBuyWithMoney = false, CanBuyWithInfluence = false,
                CanBuyWithPopulation = false, PlacementFailureFlags = "NoSite" };
            Assert(!ActionAvailabilityEvaluator.IsArchivedDeposit(row) &&
                ActionAvailabilityEvaluator.FormatDepositDevelopmentStatus(row).Contains("NoSite") &&
                !SimulationOrderToolHandler.FormatDepositOptionDiagnostics(row).Contains("old command"),
                "Stale recommendation or aggregate availability overrode a denied native purchase.");
            var city = v.Settlements.Single();
            row.CatalogMatchCount = 2;
            row.SimulationCatalogMatchCount = 2;
            row.CanBuyWithMoney = true;
            row.ResourceName = "Resource17";
            row.ExtractorDefinitionName = "Extractor";
            city.DepositDevelopmentOptions = new() { row };
            var deposits = EnginePanelInspector.FormatDepositDevelopmentOptionsLines(city, v);
            Assert(deposits.Contains("multiple catalog entries") && deposits.Contains("Money=yes total=unknown") &&
                !deposits.Contains("old command"), "Duplicate vendor selection fabricated a price or suppressed native permission.");
            city.LiveMeasures = new() { PublicOrderGainInPercent = 0, PublicOrderGain = -3 };
            string panel = EnginePanelInspector.InspectPanel(v, "cities", city.SettlementGuid.ToString());
            Assert(panel.Contains("Current change (points/t)=0") && !panel.Contains("Current change (points/t)=-3"),
                "Archived order gain overrode an observed zero change.");
            city.LiveMeasures = new() { PublicOrderPositiveTrend=8, PublicOrderNegativeTrend=-8 };
            city.StabilityCurrent=31; city.StabilityTarget=75;
            string Read()=>EnginePanelInspector.InspectPanel(v,"cities",city.SettlementGuid.ToString());
            Assert(!Read().Contains("Current change (points/t)="), "Missing department gain was computed from trend.");
            city.LiveMeasures.NativePublicOrderGainPoints=-1.125m;
            Assert(Read().Contains("Current change (points/t)=-1.125 (engine)"), "Native points rescaled.");
            city.LiveMeasures.NativePublicOrderGainPoints=0m;
            Assert(Read().Contains("Current change (points/t)=0 (engine)"), "Native zero masked.");
            city.LiveMeasures.NativePublicOrderGainPoints=0.017m;
            city.LiveMeasures.ExactYields=new(){PublicOrderGainInPercent=0m};
            Assert(Read().Contains("Current change (points/t)=0.017 (engine)") && Read().Contains("UI change (fraction)=0"),
                "The scaled display hid a small native change.");
            city.LiveMeasures.NativePublicOrderGainPoints=null;
            Assert(Read().Contains("Current change (points/t)=0") && !Read().Contains("0.017 (engine)"),
                "Missing department points were inferred from a stale result.");
            var timer=new EmpireWideConstructionDto { RawProductionTimer=int.MaxValue, IsFrozen=true };
            Assert(timer.TimerState()=="Frozen", "Frozen state lost behind sentinel timer.");
        });

        Run("City17. City action expense checks preserve zero, unavailable and thousandths", () =>
        {
            var v = Batch2BaseView(1);
            var city = v.Settlements.Single();
            city.SettlementActionSummaries.Clear();
            city.ProcessionAction = new() { IsAvailable = true };
            CityActionQuote Read() => CityActionQuote.Read(v, city, "procession")!;
            Assert(Read().Costs == "cost unavailable", "Unreported expense became a free action.");
            city.ProcessionAction.MoneyCost = city.ProcessionAction.PopulationCost = city.ProcessionAction.InfluenceCost = 0;
            Assert(Read().Costs == "cost 0", "A free action lost its reported price.");
            city.ProcessionAction.MoneyCost = v.Economy.MoneyStock = 1000000;
            city.ProcessionAction.MoneyCostExact = 1000000.002m;
            v.Economy.MoneyStockExact = 1000000.001m;
            Assert(Read().Failure == "InsufficientMoney" && Read().Costs.Contains("1000000.002"),
                "A real fractional deficit was discarded.");
            v.Economy.MoneyStockExact = city.ProcessionAction.MoneyCostExact;
            Assert(Read().Failure == "", "Exact matching balance was rejected.");
        });

        Run("City17. Own city figures and catalog durations keep thousandths and observed zeroes", () =>
        {
            var v = Batch2BaseView(1);
            var city = v.Settlements.Single();
            city.Status = "City";
            city.Yields = new() { Industry = 1000000, Food = 0, Faith = 0, Money = -0.001f };
            city.Population = 1000000;
            city.PopulationLimit = 1000001;
            city.PopulationConsumption = null;
            city.ScienceModeActive = true;
            city.UiInputs = new() { AffinityModeRemainingActiveDuration = 1000001 };
            city.LiveMeasures = new()
            {
                ExactYields = new()
                {
                    Population = 1000000.001m, Industry = 1000000.002m, FoodProduced = 0m,
                    Science = null, Money = -0.001m, Faith = 0, StabilityTarget = 63.001m,
                    ProductionNetBeforeAffinityBonus = 1000000.003m, ScienceNetBeforeAffinityBonus = 0,
                    MaxPopulationGainedPerTurn = 1000000.004m
                },
                ProductionNetAfterAffinityBonusesExact = 1000000.001m
            };
            string index = EnginePanelInspector.SettlementIndex(v);
            string jobs = EnginePanelInspector.InspectPanel(v, "cities", city.SettlementGuid + ":workforce");
            Assert(index.Contains("Pop=1000000.001/1000001") && index.Contains("F/I/M/S=0/1000000.002/-0.001/?") &&
                   index.Contains("63.001%"), "A missing, negative, zero or precise city yield changed. " + index);
            Assert(jobs.Contains("Remaining turns=1000001") && jobs.Contains("Industry before affinity=1000000.003/t") &&
                   jobs.Contains("Science before affinity=0/t") && jobs.Contains("Maximum population gained per turn=1000000.004"),
                   "A valid large UI measurement or zero was hidden. " + jobs);
            string hud = V065Prompt(v);
            Assert(hud.Contains("Industry=`+1000000.001/t` to Queue") && hud.Contains("Money=`-0.001`") &&
                   hud.Contains("Science=`?`") && hud.Contains("PopUpkeep=`?`"),
                   "A mode flag overrode the observed yield or invented an amount.");
            var row = new QueuedConstructionDto { ProductionCostExact = 1000000.002m, InvestedProductionExact = 0 };
            var offer = new AvailableConstructionDto { ProductionCostExact = row.ProductionCostExact };
            Assert(ConstructionQueueTiming.For(row, city, v).Turns == 2 &&
                   ConstructionQueueTiming.BuildLabelExact(offer, ConstructionQueueTiming.ExactCityRate(city)) == "2",
                   "One thousandth of outstanding production was rounded away.");
            city.LiveMeasures.ProductionNetAfterAffinityBonusesExact = null;
            Assert(ConstructionQueueTiming.For(row, city, v).Turns == 1,
                "An absent optional affinity property turned an actual city yield into zero.");
        });

        Run("City17. Partial FIMS and unknown versus zero sources survive transport and observation", () =>
        {
            var partial = JsonSerializer.Deserialize<FimsDto>(JsonSerializer.Serialize(new FimsDto { Food = 0, Industry = 0.001f }));
            Assert(partial is { Food: 0, Industry: 0.001f, Science: null, Money: null, Faith: null } &&
                   LiveMapDatabase.FormatFimsCompact(partial).Contains("I:+0.001") &&
                   LiveMapDatabase.FormatFimsCompact(new() { Food = 0 }) == "F:0",
                   "A missing component erased another value or became zero.");
            var city = new SettlementCompleteState();
            Assert(CityReadings.Residents(city) == null && ConstructionQueueTiming.CityRate(city) == null &&
                   ConstructionQueueTiming.RateText(city) == "?" && CityReadings.Stability(city) == null &&
                   !CityReadings.Changed(0, null) && CityReadings.Changed(1, 1.001m),
                   "Unknown city data authorized a change or hid a real one.");
            Assert(ResearchQueueTiming.Estimate(30, 0, null) == "ETA unavailable" &&
                   ResearchQueueTiming.Estimate(30, 0, 0).Contains("0 Sci/t") &&
                   ResearchQueueTiming.Estimate(30, 0, 15, 14.999m).StartsWith("~3t"),
                   "Missing, zero and fractional research rates were conflated.");
        });

        Run("City17. Shared construction and buyout receipts retain exact rates, prices and unknowns", () =>
        {
            var v = Batch2BaseView(1);
            var city = v.Settlements.Single();
            city.Status = "City";
            city.LiveMeasures = new() { ProductionNetAfterAffinityBonusesExact = 1000000.001m };
            var row = new QueuedConstructionDto
            {
                Category = "EmpireWideConstructionParticipation", DefinitionName = "participate",
                ProductionCost = 1000000, ProductionCostExact = 1000000.002m,
                InvestedProduction = 1000000, InvestedProductionExact = 1000000.001m,
                BuyoutMoneyCost = 1000000, BuyoutMoneyExact = 1000000.002m,
                BuyoutPopulationCost = 1000000, BuyoutPopulationExact = 1000000.002m,
                Presentation = new()
                {
                    MoneyAllowed = true, MoneyAffordable = true, InfluenceAllowed = true, InfluenceAffordable = true,
                    InfluenceCost = 1000000, InfluenceCostExact = 1000000.002m,
                    PopulationAllowed = true, PopulationAffordable = true, ProductionGainExact = 1000000.001m
                }
            };
            city.ConstructionQueue = new() { row };
            v.WondersAndProjects.EmpireWideConstructions = new()
            {
                new() { EmpireIndex = v.Meta.EmpireIndex, DefinitionName = "project",
                    ParticipationDefinitionName = "participate", Status = "InConstruction",
                    CostExact = 1000000.002m, InvestedExact = 0m }
            };
            var timing = ConstructionQueueTiming.For(row, city, v);
            Assert(timing.UsesPool && timing.Turns == 2 && timing.Rate == 1000000.001m &&
                   timing.UiTurns == null && BuyoutLedger.NativeProgress(row).Contains("displayed gain 1000000.001"),
                   "A rounded rate or incomplete UI row produced a false ETA.");
            Assert(BuyoutLedger.Price(row, 1000000.001m).Contains("short 0.001") &&
                   BuyoutLedger.Influence(row, 1000000.001m).Contains("short 0.001") &&
                   !BuyoutLedger.CanUsePopulation(row, 1000000.001m) &&
                   BuyoutLedger.CanUsePopulation(row, 1000000.002m) && !BuyoutLedger.CanUsePopulation(row, null),
                   "A quoted cost lost precision or an unknown population was treated as spendable.");
            city.LiveMeasures = null;
            city.Yields = new();
            var unknown = ConstructionQueueTiming.For(row, city, v);
            Assert(unknown.UsesPool && unknown.Rate == null && unknown.Turns == null,
                   "A missing contribution became a measured zero.");
        });

        Run("City17. Empire research and counters separate unavailable readings, zero and native precision", () =>
        {
            var v = Batch2BaseView(1);
            var info = v.Meta.EmpireInfo = new();
            var row = new QueuedTechnologyDto { DefinitionName = "Current", QueueIndex = 0 };
            v.Technology.Queue = new() { row };
            v.Economy.ResearchNet = 1;
            Assert(info.ResearchStock == null && info.EmpireStability == null && info.ChangeCapitalRemainingCooldown == null &&
                   ResearchQueueTiming.Progress(v, row) == "?/?" && ResearchQueueTiming.Turns(v,row) == null,
                   "An unavailable research quote produced a measured zero or an ETA.");
            row.Cost = 1000000;
            row.CostExact = 1000000.003m;
            row.InvestedScience = 1000000;
            row.InvestedScienceExact = 1000000.001m;
            v.Economy.ResearchNetExact = 0.001m;
            var tech = info.CurrentTechnologyInfo = new()
            {
                IndexInQueue = 0, TechnologyDefinitionName = "Different", ResearchCost = 0,
                ResearchCostExact = 0m, NumberOfRemainingResearchTurn = 0
            };
            Assert(ResearchQueueTiming.Progress(v,row) == "1000000.001/1000000.003" && ResearchQueueTiming.Turns(v,row) == 2,
                   "Unrelated research or rounded investment overrode the matched row.");
            tech.TechnologyDefinitionName = row.DefinitionName;
            Assert(ResearchQueueTiming.Progress(v,row) == "1000000.001/0" && ResearchQueueTiming.Turns(v,row) == 0,
                   "An observed zero-cost, zero-turn UI reading was discarded.");
            info.ResearchStock = 1000000;
            info.ResearchStockExact = 1000000.001m;
            info.EmpireStability = 0;
            info.ChangeCapitalRemainingCooldown = 0;
            info.CurrentAgentCount = 0;
            info.EraStarCatchupInfos = new() { new() { Score = 0, PointsPerTurn = 0, ThresholdExact = 1000000.002m } };
            tech.ResearchInvestedInPercentExact = 0.001m;
            tech.ResearchGainInPercentExact = 0;
            var panel = EnginePanelInspector.InspectPanel(v, "economy", null);
            foreach (string token in new[] { "ResearchStock=`1000000.001`", "Agents=`0/?`", "EmpireStability=0",
                         "ChangeCapitalCd=0t", "Invested=0.1%", "Gain=0%", "Threshold=1000000.002" })
                Batch2AssertContains(panel, token, "EmpireInfo must report measured and partial values");
        });

        Run("City17. Maxed stars keep measured score and earned rewards without inventing a next goal", () =>
        {
            var v = Batch2BaseView(1);
            var s = new EraStarDto { DefinitionName = "Study", Orientation = "Scientist", MaxLevel = 2, UnlockedLevel = 2,
                CurrentScore = 1000000, CurrentScoreExact = 1000000.003m, NextThresholdExact = 12345m, FameRewardExact = 12345m,
                AllThresholds = new() { null, 1000000 }, AllThresholdsExact = new() { null, 1000000.002m },
                EarnedTiers = new() { new() { Level = 1, UnlockedRewardExact = 0m },
                    new() { Level = 2, UnlockedRewardExact = 43.001m } } };
            v.EraAndCulture.EraStars = new() { s };
            var panel = EnginePanelInspector.InspectPanel(v, "cultures", "stars");
            Assert(panel.Contains("MAXED") && panel.Contains("1000000.003") && panel.Contains("L1 (reward 0 Fame)") &&
                   panel.Contains("L2 (target 1000000.002, reward 43.001 Fame)") && !panel.Contains("12345"),
                   "A missing threshold shifted tiers or a completed objective gained a fictitious next tier. " + panel);
            s.CurrentScore = null;
            s.CurrentScoreExact = null;
            Assert(EraProgress.ScoreText(s) == "unknown" && EraProgress.Target(s) == null && EraProgress.RewardAmount(s) == null,
                   "A completed tier with no current reading acquired a score or a new reward.");
        });

        Run("City17. Public end rules preserve unknown activation, exact pollution and final-only Fame", () =>
        {
            var v = Batch2BaseView(1);
            var e = v.Meta.EndGame;
            e.EndGameStatus = "LastTurn";
            e.Conditions = new()
            {
                new() { TypeName = "Awaiting" }, new() { TypeName = "Disabled", IsEnabled = false },
                new() { TypeName = "HiddenRule", IsEnabled = true, IsHidden = true, ValueThresholdExact = 813.123m },
                new() { TypeName = "Pollution", IsEnabled = true },
                new() { TypeName = "ValueThreshold", ThresholdType = "Fame", ValueThresholdExact = 0, IsEnabled = true }
            };
            v.Economy.PollutionEnabled = true;
            v.Economy.GlobalPollutionStock = v.Economy.GlobalEndGamePollutionThreshold = 1000000;
            v.Economy.GlobalPollutionStockExact = 1000000.001m;
            v.Economy.GlobalEndGamePollutionThresholdExact = 1000000.002m;
            v.Meta.OwnFame = null;
            v.Meta.OwnFameExact = null;
            e.FinalRankingsAvailable = true;
            e.RankedEmpires = new() { new() { EmpireIndex = 2, Rank = 1, FinalFameExact = 978.654m } };
            EndGameViewerProgress.UpdateVisibleCounters(v);
            string rules = EnginePanelInspector.FormatEndGameStatusLine(v);
            Assert(rules.Contains("Awaiting[enabled=Unknown]") && rules.Contains("Disabled[enabled=False]") &&
                   rules.Contains("GlobalPollution=1000000.001/1000000.002") && rules.Contains("Threshold=0 Fame") &&
                   !rules.Contains("OwnFame=") && !rules.Contains("HiddenRule") && !rules.Contains("813.123") &&
                   !rules.Contains("978.654") && !V065Prompt(v).Contains("978.654"),
                   "Hidden rules, early standings, or fabricated progress appeared. " + rules);
            e.EndGameStatus = "EndGame";
            v.Meta.OwnFameExact = 0;
            EndGameViewerProgress.UpdateVisibleCounters(v);
            string final = EnginePanelInspector.FormatEndGameStatusLine(v);
            Assert(final.Contains("978.654") && final.Contains("OwnFame=0") && !final.Contains("[eliminated]"),
                   "Final precision was lost, or missing survival information was interpreted as elimination.");
        });

        Run("City17. A catalog attachment price never substitutes for a missing native verdict", () =>
        {
            var v=FieldView();
            v.Meta.IsAlive=true;
            v.Economy.CanAttachCamps=true;
            v.Economy.InfluenceStock=0;
            v.Economy.InfluenceStockExact=0;
            var row=new AttachableTerritoryDto{TerritoryIndex=33,CampSettlementGuid=1550,
                AttachCostExact=0,AttachCurrency="Influence",FailureFlags="None"};
            var city=new SettlementCompleteState{SettlementGuid=903,Status="City",MainTerritoryIndex=37,
                AttachableTerritories=[row]};
            v.Settlements=[city,new(){SettlementGuid=1550,Status="Camp",MainTerritoryIndex=33}];
            var cmd=new GameActionCommandDto{ActionType="attach_territory_to_city", Parameters=new()
                {["citySettlementGuid"]="903",["campSettlementGuid"]="1550",["territoryIndex"]="33",
                 ["cost"]="0",["currency"]="Influence"}};
            string? Check()=>SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v);
            GameActionCommandDto? Select()=>SimulationOrderToolHandler.TranslateToBridgeCommand("join","attach_outpost",
                new(){{"cityId","903"},{"outpostId","1550"}},v).Cmd;
            string Panel()=>ExpansionQuote.Format(v,row);
            var copy=JsonSerializer.Deserialize<AttachableTerritoryDto>(JsonSerializer.Serialize(row));
            Assert(copy is {CanAttachNow:null,AttachCostExact:0} && !ExpansionQuote.CanAttach(v,row) &&
                Panel().Contains("catalog only") && Panel().Contains("CanAttach=`unknown`") &&
                !Panel().Contains("AffordableNow") && Check()?.Contains("AttachmentUnknown")==true && Select()==null &&
                ActionAvailabilityEvaluator.EvaluateToolAvailability("attach_outpost",v).Reason=="AttachmentUnknown",
                "Missing attachment verification became permission or a native refusal.");
            row.CanAttachNow=false;row.FailureFlags="ActionLocked";
            Assert(Check()?.Contains("ActionLocked")==true && Panel().Contains("CanAttach=`False`") && Select()==null,
                "The native refusal did not reach the caller.");
            row.CanAttachNow=true;row.FailureFlags="None";row.AttachCostExact=null;
            Assert(!ExpansionQuote.CanAttach(v,row) && Panel().Contains("quote unavailable") &&
                Check()?.Contains("AttachmentUnknown")==true && Select()==null,"Unpriced offer treated as free.");
            row.AttachCostExact=0;
            Assert(ExpansionQuote.CanAttach(v,row) && Check()==null && Select()?.Parameters["cost"]=="0" &&
                ActionAvailabilityEvaluator.EvaluateToolAvailability("attach_outpost",v).IsAvailable,
                "A native zero cost was lost.");
            city.AttachableTerritories.Add(new(){TerritoryIndex=33,CampSettlementGuid=1550,CanAttachNow=false});
            Assert(Check()!=null && Select()==null,"A duplicate quote silently selected the first camp.");
        });

        Run("City17. Territory detachment retains unavailable, refused and accepted native readings", () =>
        {
            var v=FieldView();
            var choice=new DetachOptionDto{TerritoryIndex=34};
            var city=new SettlementCompleteState {SettlementGuid=903,Status="City",MainTerritoryIndex=37,
                AttachedTerritoryIndices=[37,34],DetachOptions=[choice]};
            v.Settlements=[city];
            var cmd=new GameActionCommandDto {ActionType="detach_territory_from_city",
                Parameters=new() {["citySettlementGuid"]="903",["territoryIndex"]="34"}};
            string? Check()=>SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v);
            var copy=JsonSerializer.Deserialize<DetachOptionDto>(JsonSerializer.Serialize(choice));
            Assert(copy is {CanDetachNow:null,FailureFlags:null} && ExpansionQuote.Detach(city).Contains("#34 unknown") &&
                Check()?.Contains("DetachmentUnknown")==true, "Unavailable detachment reading misreported.");
            choice.CanDetachNow=false;
            choice.FailureFlags="ActionLocked";
            Assert(ExpansionQuote.Detach(city).Contains("#34 ActionLocked") && Check()?.Contains("ActionLocked")==true,
                "A native refusal lost the exact flags.");
            choice.CanDetachNow=true;
            choice.FailureFlags="None";
            Assert(ExpansionQuote.Detach(city).Contains("#34 available") && Check()==null,
                "A verified territory selection was not accepted.");
            city.DetachOptions.Add(new() {TerritoryIndex=34,CanDetachNow=false,FailureFlags="ActionLocked"});
            Assert(Check()!=null,"Conflicting territory rows silently chose the first.");
        });

        Run("City17. Merge candidates remain bound to the exact destination without a preferred target", () =>
        {
            var code=V065Code("src/HumankindLLMBridge/Extractors/SettlementLegalityFacts.cs");
            Assert(!code.Contains("dto.AbsorbableCities") && !code.Contains("MergeCityOptionDto best"),
                "The bridge selected a preferred destination from the player's merge quotes.");
            var v=FieldView();
            var city=new SettlementCompleteState {SettlementGuid=10,Status="City",Name="Origin",
                AbsorbableCities=[
                    new(){TargetCityGuid=20,TargetCityName="North",CanMergeNow=true,CostExact=0,FailureFlags="None"},
                    new(){TargetCityGuid=30,TargetCityName="South",CanMergeNow=false,
                        Cost=1000000,CostExact=1000000.001m,FailureFlags="ActionLocked"}]};
            v.Settlements=[city,new(){SettlementGuid=20,Name="North",Status="City"},
                new(){SettlementGuid=30,Name="South",Status="City"}];
            string? Check(string id)=>SimulationOrderToolHandler.ValidateAgainstLiveState(new() {ActionType="merge_city",
                Parameters=new() {["cityToMergeGuid"]="10",["targetCityGuid"]=id}},v);
            string Quote()=>ExpansionQuote.Merge(city);
            Assert(Quote().Contains("targetCityId=20, Cost=0, CanMerge=True") &&
                Quote().Contains("targetCityId=30, Cost=1000000.001, CanMerge=False, Flags=ActionLocked"),
                "The panel collapsed target-specific quotations.");
            Assert(Check("20")==null && Check("30")?.Contains("ActionLocked")==true && Check("")!=null,
                "A merge approval or rejection was applied to another city.");
            city.AbsorbableCities.Reverse();
            Assert(Check("20")==null && Check("30")?.Contains("1000000.001")==true,
                "Reordering the city list changed the selected price.");
            city.AbsorbableCities.Add(new(){TargetCityGuid=20,CanMergeNow=false,FailureFlags="ActionLocked"});
            Assert(Check("20")?.Contains("MergeQuoteAmbiguous")==true,"Conflicting city rows silently chose the first.");
        });

        Run("City17. Placement failures retain primary status without exposing another selection or stale sites", () =>
        {
            var view=ExplicitQueueView();
            var city=view.Settlements[0];
            var item=city.AvailableConstructions.Single(a=>a.DefinitionName=="Quarter");
            item.AllowsBoroughExtension=false;
            var scope=PlacementIdentity.For(view.Meta,city);
            var answer=new DistrictPlacementPreviewResponseDto
            {
                Scope=scope, ViewerEmpireIndex=view.Meta.EmpireIndex, SettlementGuid=city.SettlementGuid,
                DistrictDefinitionName=item.DefinitionName, Message="unrelated diagnostic"
            };
            string Page()=>InspectionAndMetaToolHandler.ReadPlacementPage(view,view.Meta.EmpireIndex,view.Meta.Turn,
                city.SettlementGuid+":placements",null,(_,_,_)=>Task.FromResult<DistrictPlacementPreviewResponseDto?>(answer),
                CancellationToken.None).GetAwaiter().GetResult().Feedback;
            foreach(string status in new[]{"Timeout","RequestFailed","DispatchUnavailable","Stale","Incomplete"})
            {
                answer.RequestStatus=status;
                var page=Page();
                Assert(page.Contains("status="+status) && !page.Contains("unrelated diagnostic") &&
                    !page.Contains("free 0"),"Failed cursor read was lost or treated as a completed empty list. "+page);
            }
            answer.RequestStatus="unrelated diagnostic";
            Assert(!Page().Contains("unrelated diagnostic"),"Raw diagnostic reached the player.");
            answer.RequestStatus="Timeout";
            answer.ValidTiles.Add(new(){TileIndex=77,Column=1,Row=1,TerritoryIndex=3});
            Assert(!Page().Contains("Timeout"),"A failure carrying stale site data was trusted.");
            answer.ValidTiles.Clear();
            answer.ViewerEmpireIndex++;
            Assert(!Page().Contains("Timeout"),"Another player's read failure was attributed to this selection.");
            answer.ViewerEmpireIndex--;
            answer.Scope=PlacementIdentity.For(view.Meta,city);
            answer.Scope.Load="changed";
            Assert(!Page().Contains("Timeout"),"A read failure from a different load was trusted.");
            answer.Scope=scope;
            answer.Succeeded=true;
            answer.ResultFrame=view.Meta.SandboxFrame;
            Assert(Page().Contains("status=Stale"),"Success paired with Timeout was accepted.");
            answer.RequestStatus="Completed";
            Assert(Page().Contains("free 0"),"A completed evaluation with zero visible sites was dropped.");
            var source=V065Code("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs");
            Assert(source.Contains("out string status") && source.Contains("RequestStatus = state") &&
                source.Contains("return Reply(status,"),"Primary request status is not propagated.");
        });

        Run("City17. Base tile observations omit host bonuses and do not advertise an outpost estimate", () =>
        {
            var v=FieldView();
            var hex=v.Map.ExploredHexTiles[0];
            hex.BaseFims=new FimsDto {Food=2,Industry=1};
            hex.NodeFlags="Stoppable";
            string Read()=>LiveMapDatabase.ExecuteMapHex(v,hex.Column,hex.Row,null,null,1);
            foreach (var version in new[]{"0.6.17","0.6.18",ArenaRelease.Current,"0.6.17-preview",""})
            {
                v.Meta.BridgeVersion=version;
                string line=Read();
                Assert(line.Contains("Base:[F:+2, I:+1]") && line.Contains("excluding empire and city effects") &&
                    line.Contains("Outpost placement yield is unknown") && !line.Contains("7HexOutpostSum"),
                    "The player was shown a fabricated placement sum or an unlabeled base yield. "+line);
            }
            hex.BaseFims=null;
            Assert(Read().Contains("Base:[Unknown]"),"An incomplete native raw table was displayed as zero.");
            var core=V065Code("src/HumankindLLMBridge/Extractors/StateExtractorCore.cs");
            var map=V065Code("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs");
            Assert(core.Contains("rawGainPerTerrainType") && core.Contains("rawGainPerPointOfInterest") &&
                core.Contains("rawGainForRiver") && core.Contains("result.Set(ref baseTerrain)") &&
                core.Contains("result.Add(ref poi)") && core.Contains("result.Add(ref water)") &&
                !core.Contains("terrainGainPerTerritory") && !core.Contains("pointOfInterestGainPerTerritory") &&
                !core.Contains("tile.FimsInfo") && !map.Contains("tile.FimsInfo"),
                "A host-specific or aggregate yield source re-entered raw tile data.");
            Assert(core.Contains("raw.At(info,PlayerPoiName(") && map.Contains("PlayerPoiName(me,worldSnap,t)") &&
                map.Contains("rawYields?.At(ti,poiName)") && core.Contains("HasResourceAppearedForEmpire(viewerEmpire,ledger)") &&
                core.Contains("deposit.TileIndex!=tileIndex") && core.Contains("!string.IsNullOrEmpty(observedPoi)"),
                "Map and placement did not share the same tested visibility gate.");
        });

        Run("City17. Bridge reads native evaluators without display limits", () =>
        {
            string Bridge(string name) => V065Code("src/HumankindLLMBridge/" + name + ".cs");
            var tooltip = Bridge("SandboxTooltipEvaluators");
            Assert(tooltip.Contains("new RequestSettlementImprovementGainsEvaluation") &&
                   tooltip.Contains("new RequestInfluenceBreakdown") && tooltip.Contains("new RequestPollutionTerritoryBreakdown") &&
                   tooltip.Contains("OwnsLiveSettlement") && tooltip.Contains("TerritoryIndex = -1"),
                "Native tooltip or viewer boundary missing.");
            Assert(tooltip.Contains("ResourceAliases.MapName(row.Name)") && tooltip.Contains("raw == row.MapResourceName") &&
                   tooltip.Contains("!row.HasAppeared") && Bridge("ResourceReceipt").Contains("TryResolveResourceType(row,"),
                "Resource receipt and native tooltip must use the same checked ledger-to-map identity.");
            Assert(Bridge("Extractors/MapAndSettlementExtractor").Contains(
                "TryCheckMergeCity(me.EmpireIndex, s.SimulationEntityGUID, adj.Settlement.SimulationEntityGUID"),
                "Merge quote direction differed from the issued order.");
            var all = Bridge("DefinitionInspector") + Bridge("DefinitionEffectCache") + Bridge("EffectMapperAccess") +
                      Bridge("Extractors/SettlementLegalityFacts") + Bridge("Extractors/MapAndSettlementExtractor");
            foreach (var limit in new[] { "MaxPlacementTilesPerDistrict", "MaxEngineOperationsPerInspection",
                         "MaxDescriptorEvaluations", "MaxResponseCharacters", "DefinitionInspectionCodes.MaxGroups",
                         "DefinitionInspectionCodes.MaxLineChars", "ConstructionDuration.WholeTurns", "SettlementAdminProjection." })
                Assert(!all.Contains(limit), "Bridge unexpectedly uses " + limit);
        });
    }
}
