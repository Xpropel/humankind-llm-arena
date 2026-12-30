using System;
using Amplitude;
using Amplitude.Framework.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using AISettlement = Amplitude.Mercury.Interop.AI.Entities.Settlement;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // The AI row can still point at a city captured during a frame transition. Require the
        // simulation reference to resolve to this exact player before and after property reads.
        internal static bool OwnsLiveSettlement(BaseSimulationEntity city, object viewer)
        {
            if (viewer == null || city == null || city.GetType().FullName != "Amplitude.Mercury.Simulation.Settlement")
                return false;
            var owner = AccessTools.Field(city.GetType(), "Empire")?.GetValue(city);
            return owner != null && ReferenceEquals(viewer, AccessTools.Property(owner.GetType(), "Entity")?.GetValue(owner, null));
        }

        // ConfirmCityCapture clears both the original reference and the
        // Captured flag. Use the live pair for a controlled city's display,
        // even when the previous AI roster still names the former owner.
        private static bool ReadControlledCityIdentity(BaseSimulationEntity city,int tile,out string flags,out int original)
        {
            flags=null;
            original=-1;
            try
            {
                var type=city.GetType();
                if (!(AccessTools.Field(type,"SettlementStatus")?.GetValue(city) is Amplitude.Mercury.Data.Simulation.SettlementStatuses status) ||
                    status!=Amplitude.Mercury.Data.Simulation.SettlementStatuses.City ||
                    !(AccessTools.Field(type,"WorldPosition")?.GetValue(city) is Amplitude.Mercury.WorldPosition position) ||
                    !position.IsWorldPositionValid() || position.ToTileIndex()!=tile ||
                    !(AccessTools.Field(type,"CityFlags")?.GetValue(city) is Amplitude.Mercury.Simulation.CityFlags current))return false;
                flags=current.ToString();
                var reference=AccessTools.Field(type,"OriginalEmpire")?.GetValue(city);
                var former=reference==null?null:AccessTools.Property(reference.GetType(),"Entity")?.GetValue(reference);
                if (former!=null && ArmySightMembers.Index?.GetValue(former) is int index)original=index;
                return true;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
        }

        private static SettlementLiveMeasuresDto ReadSettlementLiveMeasures(
            AISettlement source, int viewerIndex, Amplitude.Mercury.Interop.SettlementInfo? ui)
        {
            if (viewerIndex < 0 || source?.Empire?.EmpireIndex != viewerIndex || source.SimulationEntityGUID == 0UL)
                return null;

            // Settlement.OnBeforeSynchronization writes placeholder zero fractions
            // for non-cities. Only the city branch evaluates the public-order RPN.
            bool cityOrder=ui.HasValue && source.SettlementStatus==Amplitude.Mercury.Data.Simulation.SettlementStatuses.City;
            var snapshot = new SettlementLiveMeasuresDto
            {
                ExactYields = new CityYieldsExactDto
                {
                    FoodProduced = NativeValue.Exact(source.FoodProduced),
                    Industry = NativeValue.Exact(source.ProductionNet),
                    Money = NativeValue.Exact(source.MoneyNet),
                    Science = NativeValue.Exact(source.ScienceNet),
                    Faith = NativeValue.Exact(source.FaithNetFromDistricts),
                    Population = NativeValue.Exact(source.Population),
                    PopulationLimit = NativeValue.Exact(source.PopulationLimit),
                    PopulationConsumption = NativeValue.Exact(source.PopulationConsumption),
                    MaxPopulationGainedPerTurn = NativeValue.ExactPrice(source.MaxPopulationGainedPerTurn),
                    ProductionNetBeforeAffinityBonus = NativeValue.Exact(source.ProductionNetBeforeAffinityBonus),
                    ScienceNetBeforeAffinityBonus = NativeValue.Exact(source.ScienceNetBeforeAffinityBonus),
                    StabilityCurrent = NativeValue.Exact(source.PublicOrderCurrent),
                    StabilityTarget = NativeValue.Exact(source.PublicOrderTarget),
                    Fortification = NativeValue.Exact(source.Fortification),
                    PublicOrderGainInPercent = cityOrder ? NativeValue.Exact(ui.Value.PublicOrderGainInPercent) : null
                },
                Growth = new CityGrowthDto
                {
                    Stock = NativeValue.ExactPrice(source.GrowthStock),
                    Limit = NativeValue.ExactPrice(source.GrowthLimit),
                    Net = NativeValue.Exact(source.GrowthNet),
                    GainOrLoss = NativeValue.Exact(source.GrowthGainOrLoss)
                },
                GrowthGainOrLoss = NativeValue.Number(source.GrowthGainOrLoss),
                PublicOrderGainInPercent = cityOrder ? NativeValue.Number(ui.Value.PublicOrderGainInPercent) : null,
                GrowthGainInPercent = ui.HasValue ? NativeValue.Number(ui.Value.GrowthGainInPercent) : null,
                PollutionNet = ui.HasValue ? NativeValue.Number(ui.Value.PollutionInfo.PollutionNet) : null,
                IsInCrisis = ui?.IsInCrisis
            };
            try
            {
                var viewer = SandboxAccess.TryGetSimMajorEmpire(viewerIndex);
                var city = SandboxAccess.TryGetSimulationEntity(source.SimulationEntityGUID);
                if (!OwnsLiveSettlement(city, viewer)) return snapshot;

                decimal? ReadExact(string name, bool nonNegative = false)
                {
                    try
                    {
                        if (!city.TryGetPropertyValue(name, out FixedPoint raw)) return null;
                        return nonNegative ? NativeValue.ExactPrice(raw) : NativeValue.Exact(raw);
                    }
                    catch { CaptureDiagnostics.Unavailable(); return null; } // A missing optional property must not erase other measurements.
                }

                float? Read(string name, bool nonNegative = false) => (float?)ReadExact(name, nonNegative);

                var growth = new CityGrowthDto
                {
                    Stock = snapshot.Growth.Stock, Limit = snapshot.Growth.Limit, Net = snapshot.Growth.Net,
                    GainOrLoss = snapshot.Growth.GainOrLoss,
                    Gain = ReadExact("GrowthGain"), Loss = ReadExact("GrowthLoss")
                };
                var live = new SettlementLiveMeasuresDto
                {
                    ExactYields = snapshot.ExactYields,
                    ProductionNetAfterAffinityBonusesExact = ReadExact("ProductionNetAfterAffinityBonuses"),
                    ScienceNetAfterAffinityBonusesExact = ReadExact("ScienceNetAfterAffinityBonuses"),
                    GrowthGainOrLoss = snapshot.GrowthGainOrLoss,
                    PublicOrderGainInPercent = snapshot.PublicOrderGainInPercent,
                    GrowthGainInPercent = snapshot.GrowthGainInPercent,
                    PollutionNet = Read("PollutionNet") ?? snapshot.PollutionNet,
                    IsInCrisis = snapshot.IsInCrisis,
                    Growth = growth,
                    GrowthGain = (float?)growth.Gain,
                    GrowthLoss = (float?)growth.Loss,
                    LastPopulationDeltaFromGrowth = Read("LastPopulationDeltaFromGrowth"),
                    MaxPopulationLostPerTurn = Read("MaxPopulationLostPerTurn", true),
                    UnemployedPopulation = Read("UnemployedPopulation", true),
                    QueuedPopulation = Read("QueuedPopulation", true),
                    InvestedPopulation = Read("InvestedPopulation", true),
                    MilitaryPopulationShare = Read("MilitaryPopulationShare", true),
                    MilitaryConsumptionExact = ReadExact("MilitaryConsumption"),
                    TotalConsumption = Read("TotalConsumption"),
                    TerritoryExtensionInstability = Read("TerritoryExtensionInstability"),
                    StabilityPerStationedUnit = Read("StabilityPerStationedUnit"),
                    PublicOrderMinimum = Read("PublicOrderMinimum"),
                    PublicOrderMaximum = Read("PublicOrderMaximum"),
                    PublicOrderPositiveTrend = Read("PublicOrderPositiveTrend"),
                    PublicOrderNegativeTrend = Read("PublicOrderNegativeTrend"),
                    FollowerCount = Read("FollowerCount", true),
                    NonFollowerCount = Read("NonFollowerCount", true),
                    StateReligionTerritoryCount = Read("StateReligionTerritoryCount", true),
                    StabilityImpactPerNonFollower = Read("StabilityImpactPerNonFollower"),
                    FaithPerFollowerBonus = Read("FaithPerFollowerBonus"),
                    SumOfFaithInSettlementExact = ReadExact("SumOfFaithInSettlement"),
                    CrisisProgressionDelayExact = ReadExact("CrisisProgressionDelay"),
                    BadEventProbabilityMultiplierExact = ReadExact("BadEventProbabilityMultiplier")
                };
                live.ProductionNetAfterAffinityBonuses = (float?)live.ProductionNetAfterAffinityBonusesExact;
                live.ScienceNetAfterAffinityBonuses = (float?)live.ScienceNetAfterAffinityBonusesExact;
                live.MilitaryConsumption = (float?)live.MilitaryConsumptionExact;
                live.SumOfFaithInSettlement = (float?)live.SumOfFaithInSettlementExact;
                if (OwnsLiveSettlement(city, viewer)) return live;
            }
            catch { CaptureDiagnostics.Unavailable(); /* Only the owner-filtered snapshot is available during loading. */ }
            return snapshot;
        }
    }
}
