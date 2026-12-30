using System.Reflection;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal static class Round20PollutionEffectsAndHardcoding20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
            {
                return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate repo root.");
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat = 0) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = "0.6.20",
            GameId = "r20-test",
            LoadId = "r20-load",
            Turn = 120,
            SandboxFrame = 4200,
            EmpireIndex = seat,
            WorldWidth = 60,
            WorldHeight = 36,
            WorldWrap = true,
            IsAlive = true
        },
        EraAndCulture = new EraAndCultureState { CurrentEraIndex = 5 },
        Economy = new EconomyAndResourcesState { PollutionEnabled = true }
    };

    internal static void Register(Action<string, Action> run)
    {
        run("R20-P01: Pollution atmosphere ladder, native ETA, own-territory live pollution, foreign anti-leak & poolIndex hygiene", () =>
        {
            var view = BuildBaseView(seat: 1);
            view.Meta.EmpireInfo.CapitalSettlementIndex = 14;
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 7701UL,
                Name = "Nineveh",
                Status = "City",
                IsCapital = true,
                MainTerritoryIndex = 10
            });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 10, Name = "OwnCore", OwnerEmpireIndex = 1, Claimed = true });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 20, Name = "ForeignBorder", OwnerEmpireIndex = 2, Claimed = true });
            view.Economy.GlobalPollutionStockExact = 8500m;
            view.Economy.GlobalPollutionNetExact = 250m;
            view.Economy.GlobalEndGamePollutionThresholdExact = 50000m;
            view.Economy.EmpirePollutionStockExact = 4200m;
            view.Economy.EmpirePollutionNetExact = 135m;

            var climate = new ClimateAndTimelineDto
            {
                TimelineDefinitionName = "Default",
                StartingEraIndex = 0,
                EndingEraIndex = 6,
                GlobalEraIndex = 5,
                IsPollutionDisabled = false,
                HasWorldPollutionStarted = true,
                AtmospherePollutionLevel = 0,
                AtmospherePollutionLevelName = "Low Atmosphere Pollution",
                AtmospherePollutionStatusName = "Low Pollution",
                AtmosphericPollutionStatusCategoryName = "Atmosphere Pollution",
                AtmosphereWorldSizeFactorExact = 1.5m,
                WorldAtmospherePollutionStockExact = 8500m,
                WorldAtmospherePollutionNetExact = 250m,
                NextAtmospherePollutionThresholdExact = 15000m,
                TurnsToNextAtmosphereThresholdExact = 26m,
                EndGamePollutionThresholdExact = 50000m,
                AtmospherePollutionTiers = new List<AtmospherePollutionTierDto>
                {
                    new() { Level = 0, LevelName = "Low", StatusName = "Low Pollution", ThresholdExact = 5000m, TopPolluterFameBonusExact = -250m },
                    new() { Level = 1, LevelName = "Moderate", StatusName = "Moderate Pollution", ThresholdExact = 15000m, TopPolluterFameBonusExact = -500m },
                    new() { Level = 2, LevelName = "High", StatusName = "High Pollution", ThresholdExact = 30000m, TopPolluterFameBonusExact = -1000m }
                }
            };
            var relTerr = new ReligionBarriersAndTerritoriesDto
            {
                TerritoryFaithDetails = new List<TerritoryFaithDetailDto>
                {
                    new()
                    {
                        TerritoryIndex = 10,
                        FaithDefenceExact = 0m,
                        LastPollutionLevelApplied = -1,
                        LivePollutionNetExact = 18m,
                        LivePollutionLevel = 1,
                        LivePollutionStatus = "Polluted",
                        NextTerritoryPollutionThresholdExact = 30m
                    },
                    new()
                    {
                        // Foreign territory: all own-only live pollution fields MUST stay null
                        TerritoryIndex = 20,
                        FaithDefenceExact = 5m
                    }
                }
            };
            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 1,
                Turn = 120,
                SandboxFrame = 4200,
                ClimateAndTimeline = climate,
                ReligionBarriersAndTerritories = relTerr
            };

            // JSON round-trip check
            string json = JsonSerializer.Serialize(view.LateSocietyEconomy);
            var roundTripped = JsonSerializer.Deserialize<LateSocietyEconomyTelemetryDto>(json);
            Assert(roundTripped?.ClimateAndTimeline?.AtmospherePollutionTiers.Count == 3 &&
                   roundTripped.ClimateAndTimeline.TurnsToNextAtmosphereThresholdExact == 26m &&
                   roundTripped.ReligionBarriersAndTerritories?.TerritoryFaithDetails[0].LivePollutionNetExact == 18m &&
                   roundTripped.ReligionBarriersAndTerritories?.TerritoryFaithDetails[1].LivePollutionNetExact == null &&
                   roundTripped.ReligionBarriersAndTerritories?.TerritoryFaithDetails[1].LivePollutionLevel == null &&
                   roundTripped.ReligionBarriersAndTerritories?.TerritoryFaithDetails[1].LivePollutionStatus == null &&
                   roundTripped.ReligionBarriersAndTerritories?.TerritoryFaithDetails[1].NextTerritoryPollutionThresholdExact == null,
                "LateSocietyEconomy pollution DTO round-trip failed or leaked foreign live pollution.");

            string econ = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econ.Contains("Atmosphere Pollution Ladder", StringComparison.Ordinal) &&
                   econ.Contains("Low Atmosphere Pollution", StringComparison.Ordinal) &&
                   econ.Contains("NextThreshold=`15000`", StringComparison.Ordinal) &&
                   econ.Contains("NativeETA=`26`t", StringComparison.Ordinal) &&
                   econ.Contains("Own Territory Live Pollution", StringComparison.Ordinal) &&
                   econ.Contains("Terr#10: Net=`+18/t`, Level=`1`, Status=`Polluted`, NextThr=`30`", StringComparison.Ordinal) &&
                   !econ.Contains("Terr#20", StringComparison.Ordinal) &&
                   econ.Contains("CapitalSettlement=Nineveh (`cityId=7701`)", StringComparison.Ordinal) &&
                   !econ.Contains("poolIndex=", StringComparison.Ordinal),
                $"Economy panel pollution ladder / live territory / poolIndex hygiene failed:\n{econ}");

            string lateClimate = LateSocietyEconomyPanels.FormatClimateAndTimeline(view, climate);
            Assert(lateClimate.Contains("LevelName=`Low Atmosphere Pollution`", StringComparison.Ordinal) &&
                   lateClimate.Contains("NextThreshold=`15000`", StringComparison.Ordinal) &&
                   lateClimate.Contains("TurnsToNextThreshold=`26`", StringComparison.Ordinal) &&
                   lateClimate.Contains("Atmosphere Pollution Ladder (3)", StringComparison.Ordinal),
                $"LateSocietyEconomyPanels.FormatClimateAndTimeline missing ladder/ETA:\n{lateClimate}");

            // Edge: net <= 0 -> TurnsToNextAtmosphereThresholdExact == null -> explicit no-increase notice
            climate.WorldAtmospherePollutionNetExact = -5m;
            climate.TurnsToNextAtmosphereThresholdExact = null;
            string econStable = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econStable.Contains("no increase (net <= 0)", StringComparison.Ordinal),
                $"Economy panel must indicate net <= 0 when TurnsToNextAtmosphereThresholdExact is null:\n{econStable}");

            // Edge: max tier reached -> NextThreshold == null -> MaxTierReached
            climate.AtmospherePollutionLevel = 2;
            climate.NextAtmospherePollutionThresholdExact = null;
            string econMax = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econMax.Contains("NextThreshold=MaxTierReached", StringComparison.Ordinal),
                $"Economy panel must indicate MaxTierReached at top atmosphere tier:\n{econMax}");

            // Own territory with non-zero LivePollutionNetExact must NOT be collapsed into baseline; foreign stays null/omitted
            string lateRel = LateSocietyEconomyPanels.FormatReligionBarriersAndTerritories(view, relTerr, compactBaseline: true);
            Assert(lateRel.Contains("OwnCore", StringComparison.Ordinal) &&
                   lateRel.Contains("LivePollNet=`+18`", StringComparison.Ordinal) &&
                   lateRel.Contains("LivePollLevel=`1`", StringComparison.Ordinal) &&
                   lateRel.Contains("LivePollStatus=`Polluted`", StringComparison.Ordinal) &&
                   lateRel.Contains("NextTerrPollThreshold=`30`", StringComparison.Ordinal),
                $"Own territory live pollution missing from LateSocietyEconomyPanels:\n{lateRel}");
            int foreignLineIdx = lateRel.IndexOf("ForeignBorder", StringComparison.Ordinal);
            Assert(foreignLineIdx >= 0, "ForeignBorder row missing.");
            string foreignLine = lateRel.Substring(foreignLineIdx).Split('\n')[0];
            Assert(!foreignLine.Contains("LivePollNet", StringComparison.Ordinal) &&
                   !foreignLine.Contains("LivePollLevel", StringComparison.Ordinal) &&
                   !foreignLine.Contains("LivePollStatus", StringComparison.Ordinal) &&
                   !foreignLine.Contains("NextTerrPollThreshold", StringComparison.Ordinal),
                $"Foreign territory row must never render live pollution fields:\n{foreignLine}");

            // Static anti-leak verification on Bridge extractor source
            string root = FindRepoRoot();
            string lse = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "LateSocietyEconomyExtractor.cs"));
            int relStart = lse.IndexOf("private static ReligionBarriersAndTerritoriesDto ExtractReligionBarriersAndTerritories(", StringComparison.Ordinal);
            int relEnd = lse.IndexOf("private static void ExtractNationalProjectLiveBonuses(", relStart, StringComparison.Ordinal);
            string relBody = lse.Substring(relStart, relEnd - relStart);
            int ownIdx = relBody.IndexOf("if (isOwn)", StringComparison.Ordinal);
            string foreignPart = relBody.Substring(0, ownIdx);
            string ownPart = relBody.Substring(ownIdx);
            foreach (string field in new[] { "LivePollutionNetExact", "LivePollutionLevel", "LivePollutionStatus", "NextTerritoryPollutionThresholdExact" })
            {
                Assert(!foreignPart.Contains(field, StringComparison.Ordinal) && ownPart.Contains(field, StringComparison.Ordinal),
                    $"ExtractReligionBarriersAndTerritories must guard {field} strictly inside if (isOwn).");
            }
            string pools = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "LateWarL1Pools.cs"));
            Assert(pools.Contains("GetAtmospherePollutionThresholdValue(i, worldSizeFactor)", StringComparison.Ordinal) &&
                   pools.Contains("TryReadWorldPonctualPollutionSum", StringComparison.Ordinal) &&
                   pools.Contains("TryReadViewerEmpirePollutionNet", StringComparison.Ordinal),
                "LateWarL1Pools must use native GetAtmospherePollutionThresholdValue and expose PonctualPollution helpers.");
        });

        run("R20-E02: Luxury Flat/Scaled split, Constructible native effects, Wonder viewer-scoped events & DefinitionEffectCache monotonic clock", () =>
        {
            var view = BuildBaseView(seat: 0);
            var saffron = new EmpireResourceStateDto
            {
                Name = "Luxury09",
                MapResourceName = "Resource09",
                LocalizedName = "Saffron",
                IsStrategic = false,
                HasAppeared = true,
                IsDiscovered = true,
                TotalAccessCountExact = 3m,
                TotalAccessCount = 3f,
                EffectLines = new List<string> { "+4 Stability on Cities", "+5% Industry on Cities" },
                FlatEffectLines = new List<string> { "+4 Stability on Cities" },
                ScaledEffectLines = new List<string> { "+5% Industry on Cities" }
            };
            view.Economy.Resources.Add(saffron);

            string econ = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econ.Contains("FirstAccess(Flat): +4 Stability on Cities", StringComparison.Ordinal) &&
                   econ.Contains("PerCopy(Scaled): +5% Industry on Cities", StringComparison.Ordinal),
                $"Economy panel must display explicit Luxury Flat vs PerCopy split:\n{econ}");

            string root = FindRepoRoot();
            string formatter = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "NativeDescriptorEffectFormatter.cs"));
            Assert(formatter.Contains("SimulationEvaluatorHelper.Category.ResourceFirstAccess", StringComparison.Ordinal) &&
                   formatter.Contains("PopulateConstructibleEffects", StringComparison.Ordinal) &&
                   !formatter.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !formatter.Contains("LocalEmpire", StringComparison.Ordinal),
                "NativeDescriptorEffectFormatter must split Luxury descriptors by ResourceFirstAccess and provide L4 PopulateConstructibleEffects without EffectMapper/LocalEmpire.");

            string mapSett = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MapAndSettlementExtractor.cs"));
            Assert(mapSett.Contains("NativeDescriptorEffectFormatter.PopulateConstructibleEffects(acDto, ac.ConstructibleDefinition)", StringComparison.Ordinal),
                "MapAndSettlementExtractor must populate AvailableConstructionDto.EffectLines via NativeDescriptorEffectFormatter.");

            string inspector = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "DefinitionInspector.cs")) +
                               File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "DefinitionInspector.Helpers.cs"));
            Assert(inspector.Contains("SimulationEvaluatorHelper.Category.ResourceFirstAccess", StringComparison.Ordinal) &&
                   inspector.Contains("OwnerSimulationEventEffects", StringComparison.Ordinal) &&
                   inspector.Contains("FirstOwnerSimulationEventEffects", StringComparison.Ordinal) &&
                   inspector.Contains("OverallSimulationEventEffects", StringComparison.Ordinal),
                "DefinitionInspector must split luxury descriptors and evaluate Owner/FirstOwner/Overall wonder simulation events.");

            string cache = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "DefinitionEffectCache.cs"));
            Assert(cache.Contains("Interlocked.Increment(ref _accessClock)", StringComparison.Ordinal) &&
                   !cache.Contains("Environment.TickCount", StringComparison.Ordinal),
                "DefinitionEffectCache must use monotonic Interlocked.Increment(ref _accessClock) instead of 32-bit Environment.TickCount.");
        });

        run("R20-L03: Bridge cache resets, synchronous L1 FameGainBonus/EmpireInfo backing & CivicChoiceNativeEffects typo cleanup", () =>
        {
            string root = FindRepoRoot();
            string csd = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "CityStatusDurations.cs"));
            string hook = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.cs"));
            Assert(csd.Contains("internal static void Reset()", StringComparison.Ordinal) &&
                   hook.Contains("CityStatusDurations.Reset();", StringComparison.Ordinal) &&
                   hook.Contains("LateWarTelemetryExtractor.ClearLiveEntityMapsCache();", StringComparison.Ordinal),
                "SnapshotSyncHook must reset CityStatusDurations in ClearLocked() and clear LateWarTelemetryExtractor live maps in InvalidateCache().");

            string wonders = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SocietyWondersEventsExtractor.WondersProjects.cs"));
            Assert(wonders.Contains("MetaEraL1Facts.TryReadFameGainBonus", StringComparison.Ordinal),
                "ApplyViewerFameQuotes must prefer synchronous L1 FameGainBonus via MetaEraL1Facts.");

            string empFacts = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "EmpireInfoFacts.cs"));
            string metaL1 = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraL1Facts.cs"));
            Assert(empFacts.Contains("MetaEraL1Facts.TryReadEmpireInfoExtra", StringComparison.Ordinal) &&
                   empFacts.Contains("CultureAffinityWonderPointsBonus", StringComparison.Ordinal) &&
                   metaL1.Contains("TryReadEmpireInfoExtra", StringComparison.Ordinal) &&
                   metaL1.Contains("GetStrategicResourceAccess", StringComparison.Ordinal) &&
                   metaL1.Contains("GetLuxuryResourceAccess", StringComparison.Ordinal),
                "EmpireInfoFacts and MetaEraL1Facts must back synchronous L1 EmpireInfo fields.");

            string civicExtra = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "CivicChoiceNativeEffects.Extra.cs"));
            Assert(!civicExtra.Contains("Imerialism", StringComparison.Ordinal) &&
                   civicExtra.Contains("%Effect_ForceAntiImperialism", StringComparison.Ordinal) &&
                   civicExtra.Contains("%Effect_ForceImperialism", StringComparison.Ordinal) &&
                   civicExtra.Contains("TryNativeLocalizeSimulationEventEffect", StringComparison.Ordinal),
                "CivicChoiceNativeEffects.Extra.cs must fix Imerialism typos and prefer native SimulationEventEffect.Localize.");
        });

        run("R20-H04: Stale global flags purged, shared project nullable sum fixed & native RemainingTurns/ProductionGainPerTurnExact/IsFrozen preferred", () =>
        {
            string root = FindRepoRoot();
            foreach (string cs in Directory.GetFiles(Path.Combine(root, "src", "HumankindArena.CliHost"), "*.cs", SearchOption.AllDirectories))
            {
                string txt = File.ReadAllText(cs);
                Assert(!txt.Contains("InMemoryBridgeSupportsTier0Pantheon", StringComparison.Ordinal) &&
                       !txt.Contains("InMemoryBridgeSupportsV050Orders", StringComparison.Ordinal),
                    $"Stale mutable global flag still referenced in {cs}.");
            }

            // (a) Nullable sum-nulling fix: City A has rate 45, City B has rate null -> pooled sum is 45m (NOT null)
            var view = BuildBaseView(seat: 0);
            var ewc = new EmpireWideConstructionDto
            {
                EmpireIndex = 0,
                DefinitionName = "Extension_ArtificialWonder_Era2_ColossusOfRhodes",
                ParticipationDefinitionName = "Extension_ArtificialWonderParticipation_Era2_ColossusOfRhodes",
                Status = "InConstruction",
                TileIndex = 125,
                CostExact = 900m,
                InvestedExact = 450m
            };
            view.WondersAndProjects.EmpireWideConstructions.Add(ewc);
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1001UL,
                Name = "CityA",
                Status = "City",
                Yields = new FimsDto { Industry = 45f },
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, DefinitionName = ewc.ParticipationDefinitionName, Category = "EmpireWideConstructionParticipation" }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1002UL,
                Name = "CityB",
                Status = "City",
                Yields = new FimsDto { Industry = null },
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, DefinitionName = ewc.ParticipationDefinitionName, Category = "EmpireWideConstructionParticipation" }
                }
            });

            var pooled = EnginePanelInspector.ResolveSharedProjectPooledProgress(view, ewc.ParticipationDefinitionName);
            Assert(pooled.PooledActiveInd == 45m && pooled.ActiveCityCount == 2,
                $"Nullable sum-nulling bug! Expected PooledActiveInd=45m across 2 cities, got {pooled.PooledActiveInd} (active={pooled.ActiveCityCount}).");

            string partTag = EnginePanelInspector.FormatSharedConstructionParticipantsTag(view, ewc);
            Assert(partTag.Contains("Combined=+45.0 Ind/t", StringComparison.Ordinal) && partTag.Contains("(~10t pooled)", StringComparison.Ordinal),
                $"FormatSharedConstructionParticipantsTag lost known rate when sibling city had null rate:\n{partTag}");

            // (b) Native ProductionGainPerTurnExact beats null legacy ProductionGainPerTurn
            ewc.ProductionGainPerTurn = null;
            ewc.ProductionGainPerTurnExact = 90m;
            var pooledExact = EnginePanelInspector.ResolveSharedProjectPooledProgress(view, ewc.ParticipationDefinitionName);
            Assert(pooledExact.PooledActiveInd == 90m,
                $"Expected native ProductionGainPerTurnExact=90m, got {pooledExact.PooledActiveInd}.");

            // (c) Native RemainingTurns beats client division in ConstructionQueueTiming & BuildMenu & WondersPanel
            ewc.RemainingTurns = 4;
            var timingNative = ConstructionQueueTiming.For(view.Settlements[0].ConstructionQueue[0], view.Settlements[0], view);
            Assert(timingNative.Turns == 4 && !timingNative.Blocked,
                $"ConstructionQueueTiming must prefer native RemainingTurns=4, got Turns={timingNative.Turns}, Blocked={timingNative.Blocked}.");

            string partTagNative = EnginePanelInspector.FormatSharedConstructionParticipantsTag(view, ewc);
            Assert(partTagNative.Contains("(~4t pooled)", StringComparison.Ordinal),
                $"FormatSharedConstructionParticipantsTag must prefer native RemainingTurns=4:\n{partTagNative}");

            view.Settlements[0].AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = ewc.ParticipationDefinitionName,
                LocalizedName = "Colossus Participation",
                Category = "EmpireWideConstructionParticipation",
                IsSharedParticipation = true,
                IsPositionable = false,
                IsAvailable = true
            });
            string buildMenuNative = EnginePanelInspector.FormatCitySelectableBuildMenu(view.Settlements[0], view);
            Assert(buildMenuNative.Contains("**`4`t** (native pooled ETA)", StringComparison.Ordinal),
                $"Build menu must show native pooled ETA 4t:\n{buildMenuNative}");

            // (d) Frozen shared project sets Blocked=true, Turns=null and renders FROZEN (never finite turns)
            ewc.IsFrozen = true;
            var timingFrozen = ConstructionQueueTiming.For(view.Settlements[0].ConstructionQueue[0], view.Settlements[0], view);
            Assert(timingFrozen.Blocked && timingFrozen.Turns == null,
                $"Frozen shared project must set Blocked=true and Turns=null (got Blocked={timingFrozen.Blocked}, Turns={timingFrozen.Turns}).");
            string buildMenuFrozen = EnginePanelInspector.FormatCitySelectableBuildMenu(view.Settlements[0], view);
            Assert(buildMenuFrozen.Contains("**FROZEN**", StringComparison.Ordinal),
                $"Frozen shared project must render FROZEN in build menu:\n{buildMenuFrozen}");
            string partTagFrozen = EnginePanelInspector.FormatSharedConstructionParticipantsTag(view, ewc);
            Assert(partTagFrozen.Contains("(frozen)", StringComparison.Ordinal) && !partTagFrozen.Contains("pooled)", StringComparison.Ordinal),
                $"Frozen shared project must render (frozen) without finite pooled ETA:\n{partTagFrozen}");
        });

        run("R20-C05: Native constructible categorization, PromptCompaction Repeatables retention & OrderFailureLiveEcho live ParticipationDefinitionName", () =>
        {
            var customInfra = new AvailableConstructionDto { DefinitionName = "ModdedGranary", Category = "SettlementImprovement", IsAvailable = true };
            var customUnit = new AvailableConstructionDto { DefinitionName = "ModdedKnight", Category = "Unit", IsAvailable = true };
            var customAction = new AvailableConstructionDto { DefinitionName = "ModdedAction", Category = "ConstructibleAction", IsAvailable = true };
            var customRepeatable = new AvailableConstructionDto
            {
                DefinitionName = "PublicCeremony_HarvestFestival",
                LocalizedName = "Harvest Festival",
                Category = "Repeatable",
                IsPositionable = false,
                IsAvailable = true,
                ProductionCostExact = 150m
            };

            Assert(EnginePanelInspector.IsInfrastructureConstructible(customInfra) && !EnginePanelInspector.RequiresMapHex(customInfra),
                "SettlementImprovement must classify as Infrastructure via Category without Infrastructure_ prefix.");
            Assert(EnginePanelInspector.IsUnitConstructible(customUnit) && !EnginePanelInspector.RequiresMapHex(customUnit),
                "Unit must classify as Unit via Category without Unit_ substring.");
            Assert(EnginePanelInspector.IsConstructibleAction(customAction),
                "ConstructibleAction must classify via Category without ConstructibleAction prefix.");
            Assert(EnginePanelInspector.IsProjectOrRepeatableConstructible(customRepeatable),
                "Repeatable must classify into Projects/Ceremonies.");

            // PromptCompaction.BuildCompactSettlementBuildMenu must retain Repeatables/Ceremonies
            var view = BuildBaseView(seat: 0);
            var city = new SettlementCompleteState
            {
                SettlementGuid = 5001UL,
                Name = "Athens",
                Status = "City",
                Yields = new FimsDto { Industry = 50f },
                AvailableConstructions = new List<AvailableConstructionDto> { customInfra, customUnit, customRepeatable }
            };
            view.Settlements.Add(city);

            var compactMethod = typeof(TurnPromptAssembler).GetMethod(
                "BuildCompactSettlementBuildMenu",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert(compactMethod != null, "Could not locate BuildCompactSettlementBuildMenu.");
            string compactMenu = (string)compactMethod!.Invoke(null, new object[] { city, view })!;
            Assert(compactMenu.Contains("`1` Projects/Ceremonies", StringComparison.Ordinal) &&
                   compactMenu.Contains("PublicCeremony_HarvestFestival", StringComparison.Ordinal),
                $"PromptCompaction silently dropped Repeatables/Ceremonies:\n{compactMenu}");

            // OrderFailureLiveEcho resolves non-prefix participation name from live EmpireWideConstructionDto.ParticipationDefinitionName
            var customEwc = new EmpireWideConstructionDto
            {
                EmpireIndex = 0,
                DefinitionName = "CustomGrandMonument",
                ParticipationDefinitionName = "Fund_GrandMonument_CustomAlias",
                Status = "InConstruction",
                Invested = 200f,
                Cost = 1000f,
                TileIndex = 77
            };
            view.WondersAndProjects.EmpireWideConstructions.Add(customEwc);
            string echo = SimulationOrderToolHandler.FormatLiveQueueActionEcho(
                new GameActionCommandDto
                {
                    ActionType = "participate_shared_project",
                    Parameters = new Dictionary<string, string> { ["settlementGuid"] = "5001", ["item"] = "Fund_GrandMonument_CustomAlias" }
                },
                view);
            Assert(echo.Contains("SharedProject=(Status=InConstruction", StringComparison.Ordinal) &&
                   echo.Contains("Tile=77", StringComparison.Ordinal),
                $"OrderFailureLiveEcho failed to match live ParticipationDefinitionName:\n{echo}");
        });

        run("R20-T06: Explicit (+N more) overflow indicators across all 10 truncation sites + WonderPlacementSiteRegistry full ingestion", () =>
        {
            var view = BuildBaseView(seat: 0);
            var cliAsm = typeof(EnginePanelInspector).Assembly;
            var v065Type = cliAsm.GetType("HumankindArena.CliHost.V065RenderFacts");
            var miAffinityTargets = v065Type?.GetMethod("FormatAffinityTargetAvailability", BindingFlags.Public | BindingFlags.Static);
            Assert(miAffinityTargets != null, "Could not locate V065RenderFacts.FormatAffinityTargetAvailability.");

            // 1. V065RenderFacts Aesthete territories (>6)
            view.EraAndCulture.AffinityOrientation = "Aesthete";
            view.EraAndCulture.AffinityStatus["CooldownTurns"] = "0";
            for (int i = 0; i < 9; i++)
                view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = i + 1, OwnerEmpireIndex = 0 });
            string aesthete = (string)miAffinityTargets!.Invoke(null, new object[] { view })!;
            Assert(aesthete.Contains("+3 more; use", StringComparison.Ordinal),
                $"V065RenderFacts Aesthete missing overflow indicator:\n{aesthete}");

            // 2. V065RenderFacts Expansionist armies (>5)
            view.EraAndCulture.AffinityOrientation = "Expansionist";
            for (int i = 0; i < 8; i++)
                view.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = (ulong)(200 + i), OwnerEmpireIndex = 0, IsLocked = false, CombatStrength = 25f, IsOnWater = false, Column = i, Row = 2 });
            string expansionist = (string)miAffinityTargets!.Invoke(null, new object[] { view })!;
            Assert(expansionist.Contains("+3 more; use", StringComparison.Ordinal),
                $"V065RenderFacts Expansionist missing overflow indicator:\n{expansionist}");

            // 3. Batch2PromptFormatters locked buy_territory (>6)
            var buyCity = new SettlementCompleteState
            {
                SettlementGuid = 3000UL,
                Name = "BorderCity",
                Status = "City",
                PurchasableTerritories = Enumerable.Range(1, 9).Select(t => new BuyTerritoryOptionDto
                {
                    TerritoryIndex = t,
                    CanBuyNow = false,
                    FailureFlags = "ActionLocked"
                }).ToList()
            };
            var miBuyDiag = typeof(TurnPromptAssembler).GetMethod("FormatBuyTerritoryDiagnosticsLine", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(miBuyDiag != null, "Could not locate FormatBuyTerritoryDiagnosticsLine.");
            string buyLine = (string)miBuyDiag!.Invoke(null, new object[] { buyCity, view.Meta })!;
            Assert(buyLine.Contains("+3 more; use", StringComparison.Ordinal),
                $"Batch2PromptFormatters buy_territory missing overflow indicator:\n{buyLine}");

            // 4. Batch2PromptFormatters tech unlocks (>4)
            var techState = new TechnologyCompleteState
            {
                AllTechnologies = new List<TechnologyNodeDto>
                {
                    new()
                    {
                        DefinitionName = "Technology_Era2_Test",
                        EraIndex = 2,
                        State = "Available",
                        UnlockedActions = new List<string> { "Act1", "Act2", "Act3", "Act4", "Act5", "Act6" }
                    }
                }
            };
            var miTechDiag = typeof(TurnPromptAssembler).GetMethod("FormatTechPrerequisiteDiagnosticsLine", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(miTechDiag != null, "Could not locate FormatTechPrerequisiteDiagnosticsLine.");
            string techLine = (string)miTechDiag!.Invoke(null, new object[] { techState })!;
            Assert(techLine.Contains("+2 more; use", StringComparison.Ordinal),
                $"Batch2PromptFormatters tech unlocks missing overflow indicator:\n{techLine}");

            // 5. Batch3SpawnAndCultureRendering UnitSpawnSlots (>4)
            var spawnCity = new SettlementCompleteState
            {
                SettlementGuid = 3001UL,
                Name = "Spawnton",
                Status = "City",
                UnitSpawnSlots = Enumerable.Range(0, 6).Select(i => new UnitSpawnSlotDto
                {
                    UnitSpawnType = $"Type{i}",
                    HasSpawnPoint = true,
                    TileIndex = 10 + i,
                    Column = 10 + i,
                    Row = 1,
                    CanSelectNow = i == 5
                }).ToList()
            };
            var miSpawnPanel = typeof(EnginePanelInspector).GetMethod("FormatUnitSpawnSlotPanelLines", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(miSpawnPanel != null, "Could not locate FormatUnitSpawnSlotPanelLines.");
            var spawnList = (List<string>)miSpawnPanel!.Invoke(null, new object[] { view, spawnCity })!;
            string spawnLines = string.Join("\n", spawnList);
            Assert(spawnLines.Contains("+2 more; use map_city", StringComparison.Ordinal),
                $"Batch3SpawnAndCultureRendering missing overflow indicator:\n{spawnLines}");

            // 6. MandatoryDecisionService incoming demands (>3 distinct grievance types)
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherEmpireName = "Rival",
                DiplomaticState = "Peace",
                AvailableActions = new List<DiplomaticActionOptionDto> { new() { Action = "AcceptDemands", IsAvailable = true, CanAfford = true } }
            });
            for (int i = 0; i < 5; i++)
            {
                view.Diplomacy.Demands.Add(new DemandDto
                {
                    InitiatorEmpireIndex = 2,
                    TargetEmpireIndex = 0,
                    Status = "Pending",
                    GrievanceType = $"GrievanceKind{i}"
                });
            }
            string demandNotice = string.Join("\n", MandatoryDecisionService.EvaluateMultiTurnDeferrableNotices(view));
            Assert(demandNotice.Contains("+2 more; use view_panel", StringComparison.Ordinal),
                $"MandatoryDecisionService demand notice missing overflow indicator:\n{demandNotice}");

            // 7. DepositAvailability.SummarizeDepositBlockReasons (>3)
            var depOpts = Enumerable.Range(0, 5).Select(i => new DepositDevelopmentOptionDto
            {
                FullFailureFlags = $"ReasonFlag{i}",
                CanBuyWithMoney = false,
                CanBuyWithInfluence = false,
                CanBuyWithPopulation = false
            }).ToList();
            string depSummary = ActionAvailabilityEvaluator.SummarizeDepositBlockReasons(depOpts, maxReasons: 3);
            Assert(depSummary.Contains("+2 more; use view_panel", StringComparison.Ordinal),
                $"SummarizeDepositBlockReasons missing overflow indicator:\n{depSummary}");

            // 8. DepositAvailability.SummarizeArmyMaintenanceBlockFlags (>2)
            var blockArmies = Enumerable.Range(0, 4).Select(i => new ArmyCompleteState
            {
                ArmyGuid = (ulong)(400 + i),
                HealFailureFlags = $"HealBlock{i}",
                UpgradeFailureFlags = "None"
            }).ToList();
            string armyBlocks = ActionAvailabilityEvaluator.SummarizeArmyMaintenanceBlockFlags(blockArmies, maxEntries: 2);
            Assert(armyBlocks.Contains("+2 more; use view_panel", StringComparison.Ordinal),
                $"SummarizeArmyMaintenanceBlockFlags missing overflow indicator:\n{armyBlocks}");

            // 9. HumanTooltipCalculator.RankDistrictPlacementTiles (>topK)
            var hexMap = new Dictionary<int, HexTileCompleteState>();
            var tileOpts = new List<DistrictPlacementOptionDto>();
            for (int i = 0; i < 9; i++)
            {
                int ti = 60 + i;
                hexMap[ti] = new HexTileCompleteState { TileIndex = ti, Column = i, Row = 1, TerritoryIndex = 1, VisibilityState = "LiveVisible" };
                tileOpts.Add(new DistrictPlacementOptionDto
                {
                    TileIndex = ti,
                    Column = i,
                    Row = 1,
                    TerritoryIndex = 1,
                    HasExactEngineBreakdown = true,
                    OverallFims = new FimsDto { Food = 3f }
                });
            }
            var distCity = new SettlementCompleteState { SettlementGuid = 3002UL, Name = "Hexville", Status = "City", MainTerritoryIndex = 1 };
            var distDef = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Food",
                Category = "ExtensionDistrict",
                IsPositionable = true,
                IsAvailable = true,
                ValidPlacementTiles = tileOpts
            };
            var ranked = HumanTooltipCalculator.RankDistrictPlacementTiles(
                distCity, distDef, hexMap, 60, 36, true, topK: 4, territories: view.Map.ExploredTerritories);
            Assert(ranked.Count == 4 && ranked[3].TotalEligibleCount == 9 && ranked[3].OmittedCount == 5 &&
                   ranked[3].FormattedTooltip.Contains("+5 more; use map_city", StringComparison.Ordinal),
                $"RankDistrictPlacementTiles missing explicit overflow indicator (got count={ranked.Count}, tip={ranked.LastOrDefault()?.FormattedTooltip}).");

            // 10. CityBuildMenuFormatters compact district coords (>maxSampleCoords)
            distCity.AvailableConstructions.Add(distDef);
            view.Settlements.Add(distCity);
            view.Map.ExploredHexTiles = hexMap.Values.ToList();
            string compactCat = EnginePanelInspector.FormatCitySelectableBuildMenu(distCity, view, maxCandidatesPerDistrict: 2, compactMode: true);
            Assert(compactCat.Contains("+7 more; use map_city", StringComparison.Ordinal),
                $"Compact build menu district coords missing overflow indicator:\n{compactCat}");

            // 11. WonderPlacementSiteRegistry: zero ingestion .Take(6) cap + explicit (+N more) format-time overflow
            WonderPlacementSiteRegistry.ClearAllForTesting();
            try
            {
                var wonderDto = new ArtificialWonderDto { DefinitionName = "Extension_ArtificialWonder_Era2_Pyramids" };
                var validIndices = Enumerable.Range(0, 10).Select(i => 60 + i).ToList();
                var preview = new WonderPlacementPreviewDto
                {
                    EmpireIndex = 0,
                    DefinitionName = wonderDto.DefinitionName,
                    Succeeded = true,
                    ValidTileCount = 10,
                    ValidTiles = validIndices.Select(ti => new DistrictPlacementOptionDto { TileIndex = ti, Column = ti % 60, Row = ti / 60, TerritoryIndex = 1 }).ToList(),
                    PerSettlement = new List<WonderPlacementSiteDto>
                    {
                        new() { SettlementGuid = 3002UL, SettlementName = "Hexville", ValidTileCount = 10, ValidTileIndices = validIndices }
                    }
                };
                WonderPlacementSiteRegistry.RecordFromPreview(0, view.Meta.Turn, wonderDto.DefinitionName, preview, view.Meta.GameId, view.Meta.LoadId);
                var stored = WonderPlacementSiteRegistry.GetOwnCitySites(view, wonderDto);
                Assert(stored.Count == 1 && stored[0].SampleTiles.Count == 10,
                    $"WonderPlacementSiteRegistry must NOT truncate at ingestion (expected 10 tiles, got {stored.FirstOrDefault()?.SampleTiles.Count}).");
                string breakdown = WonderPlacementSiteRegistry.FormatEngineSiteBreakdown(view, wonderDto, includeCoords: true, maxCities: 4, maxCoordsPerCity: 3);
                Assert(breakdown.Contains("+7 more; use map_city", StringComparison.Ordinal),
                    $"WonderPlacementSiteRegistry.FormatEngineSiteBreakdown missing explicit (+7 more) overflow:\n{breakdown}");
            }
            finally
            {
                WonderPlacementSiteRegistry.ClearAllForTesting();
            }
        });
    }
}
