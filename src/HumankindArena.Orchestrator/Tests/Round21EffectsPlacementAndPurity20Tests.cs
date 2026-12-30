using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static class Round21EffectsPlacementAndPurity20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate repo root.");
    }

    private static string ReadRepoFile(params string[] parts)
    {
        var all = new string[parts.Length + 1];
        all[0] = FindRepoRoot();
        Array.Copy(parts, 0, all, 1, parts.Length);
        return File.ReadAllText(Path.Combine(all));
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat = 0) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = "0.6.20",
            GameId = "r21-test",
            LoadId = "r21-load",
            Turn = 85,
            SandboxFrame = 3100,
            EmpireIndex = seat,
            WorldWidth = 60,
            WorldHeight = 36,
            WorldWrap = true,
            IsAlive = true
        },
        EraAndCulture = new EraAndCultureState { CurrentEraIndex = 4, EraStarsRequired = 7 },
        Economy = new EconomyAndResourcesState { PollutionEnabled = true, MoneyStockExact = 5000m, InfluenceStockExact = 900m }
    };

    private static HexTileCompleteState MakeLiveHex(int col, int row, int terr, int w = 60) => new()
    {
        TileIndex = row * w + col,
        Column = col,
        Row = row,
        TerritoryIndex = terr,
        VisibilityState = "LiveVisible",
        TerrainType = "TerrainType_Grassland"
    };

    public static void Register(Action<string, Action> run)
    {
        run("R21-P0-B1: L4 NativeDescriptorEffectFormatter synergies/repeatable status/DLC cache scope/IL LeaderPriority & full SnapshotSyncHook session resets", () =>
        {
            string fmt = ReadRepoFile("src", "HumankindLLMBridge", "NativeDescriptorEffectFormatter.cs");
            Assert(fmt.Contains("CivicChoiceNativeEffects.AppendSynergyLines(impDef.SynergyReferences, lines)", StringComparison.Ordinal),
                "SettlementImprovementDefinition branch must append L4 SynergyReferences via CivicChoiceNativeEffects.AppendSynergyLines.");
            Assert(fmt.Contains("AppendRepeatableStatusEffects(repDef", StringComparison.Ordinal) &&
                   fmt.Contains("Databases.GetDatabase<StatusDefinition>(false)", StringComparison.Ordinal) &&
                   fmt.Contains("StatusDefinition.Forever", StringComparison.Ordinal) &&
                   fmt.Contains("IgnoreGameSpeed", StringComparison.Ordinal) &&
                   fmt.Contains("statusDef.CostModifier", StringComparison.Ordinal) &&
                   fmt.Contains("statusDef.Descriptor", StringComparison.Ordinal),
                "RepeatableDefinition branch must resolve StatusDefinition Descriptor, CostModifier, and base duration metadata.");
            Assert(fmt.Contains("CivicChoiceNativeEffects.ComputeActiveDlcBitmask()", StringComparison.Ordinal) &&
                   fmt.Contains("_cachedDlcMask", StringComparison.Ordinal) &&
                   fmt.Contains("ulong.MaxValue", StringComparison.Ordinal) &&
                   fmt.Contains("internal static void Reset()", StringComparison.Ordinal),
                "NativeDescriptorEffectFormatter must include DLC bitmask in cache scope (skipping cache on ulong.MaxValue) and expose Reset().");
            Assert(fmt.Contains("IsInternalUnitLeaderPriorityProperty", StringComparison.Ordinal) &&
                   fmt.Contains("\"LeaderPriority\"", StringComparison.Ordinal) &&
                   fmt.Contains("\"LandLeaderPriority\"", StringComparison.Ordinal) &&
                   fmt.Contains("\"TransportLeaderPriority\"", StringComparison.Ordinal) &&
                   fmt.Contains("TargetPropertyName", StringComparison.Ordinal) &&
                   !fmt.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !fmt.Contains("LocalEmpire", StringComparison.Ordinal),
                "NativeDescriptorEffectFormatter must use exact IL-verified Unit LeaderPriority property checks with zero EffectMapper/LocalEmpire.");

            string civic = ReadRepoFile("src", "HumankindLLMBridge", "CivicChoiceNativeEffects.cs");
            Assert(civic.Contains("internal static void Reset()", StringComparison.Ordinal) &&
                   civic.Contains("internal static void AppendSynergyLines(", StringComparison.Ordinal) &&
                   civic.Contains("DatatableElementReference[] synergyRefs", StringComparison.Ordinal),
                "CivicChoiceNativeEffects must expose Reset() and DatatableElementReference[] AppendSynergyLines.");

            string diag = ReadRepoFile("src", "HumankindLLMBridge", "CaptureDiagnostics.cs");
            string soc = ReadRepoFile("src", "HumankindLLMBridge", "Extractors", "SocietyRead.cs");
            string core = ReadRepoFile("src", "HumankindLLMBridge", "Extractors", "StateExtractorCore.cs");
            string sync = ReadRepoFile("src", "HumankindLLMBridge", "SnapshotSyncHook.cs");
            string cache = ReadRepoFile("src", "HumankindLLMBridge", "DefinitionEffectCache.cs");

            Assert(diag.Contains("internal static void Reset()", StringComparison.Ordinal), "CaptureDiagnostics must expose Reset().");
            Assert(soc.Contains("internal static void Reset()", StringComparison.Ordinal), "SocietyRead must expose Reset().");
            Assert(core.Contains("internal static void ResetSlowSections()", StringComparison.Ordinal), "CompleteHumanStateExtractor must expose ResetSlowSections().");

            int clearIdx = sync.IndexOf("private static void ClearLocked()", StringComparison.Ordinal);
            int clearEnd = sync.IndexOf("internal static void InvalidateCache()", clearIdx, StringComparison.Ordinal);
            string clearBody = sync.Substring(clearIdx, clearEnd - clearIdx);
            foreach (string token in new[]
                     {
                         "NativeDescriptorEffectFormatter.Reset()",
                         "CivicChoiceNativeEffects.Reset()",
                         "CaptureDiagnostics.Reset()",
                         "SocietyRead.Reset()",
                         "CompleteHumanStateExtractor.ResetSlowSections()",
                         "SessionCleared?.Invoke()"
                     })
            {
                Assert(clearBody.Contains(token, StringComparison.Ordinal),
                    $"SnapshotSyncHook.ClearLocked() must invoke {token}.");
            }
            Assert(!sync.Contains("DefinitionEffectCache", StringComparison.Ordinal),
                "SnapshotSyncHook.cs must not directly reference DefinitionEffectCache (per Batch3/V065 isolation); use SessionCleared event.");
            Assert(cache.Contains("SnapshotSyncHook.SessionCleared += Clear;", StringComparison.Ordinal) &&
                   cache.Contains("_scopePrepared = false;", StringComparison.Ordinal) &&
                   cache.Contains("_scopeToken += 1;", StringComparison.Ordinal),
                "DefinitionEffectCache must subscribe to SnapshotSyncHook.SessionCleared and reset scope state in Clear().");
        });

        run("R21-P0-B2A: map_city BonusResource visibility & seat-safe component breakdown vs legacy net-delta across map_city and build catalogs", () =>
        {
            var view = BuildBaseView(seat: 0);
            view.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Luxury01", MapResourceName = "Resource01", LocalizedName = "Tea", HasAppeared = true, IsDiscovered = true, IsStrategic = false });
            view.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Strategic06", MapResourceName = "Resource06", LocalizedName = "Oil", HasAppeared = false, IsDiscovered = false, IsStrategic = true });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 10, Name = "CoreTerr", OwnerEmpireIndex = 0, Claimed = true });

            var hex1 = MakeLiveHex(4, 3, 10);
            var hex2 = MakeLiveHex(5, 3, 10);
            var hex3 = MakeLiveHex(6, 3, 10);
            var hex4 = MakeLiveHex(7, 3, 10);
            view.Map.ExploredHexTiles.AddRange(new[] { hex1, hex2, hex3, hex4 });

            var seatSafeRevealed = new DistrictPlacementOptionDto
            {
                TileIndex = hex1.TileIndex, Column = 4, Row = 3, TerritoryIndex = 10,
                HasExactEngineBreakdown = true,
                BreakdownRequestStatus = "Completed",
                BreakdownFailureFlags = "None",
                BreakdownDistrictGain = new FimsDto { Food = 6f, Stability = -10f },
                SynergyOnDistrictGain = new FimsDto { Food = 3f },
                SynergyOnNeighbourGain = new FimsDto { Industry = 2f },
                BonusResource = "Luxury01"
            };
            var seatSafeHiddenResource = new DistrictPlacementOptionDto
            {
                TileIndex = hex2.TileIndex, Column = 5, Row = 3, TerritoryIndex = 10,
                HasExactEngineBreakdown = true,
                BreakdownRequestStatus = "Completed",
                BreakdownFailureFlags = "None",
                BreakdownDistrictGain = new FimsDto { Food = 4f },
                BonusResource = "Strategic06"
            };
            var legacyNetDelta = new DistrictPlacementOptionDto
            {
                TileIndex = hex3.TileIndex, Column = 6, Row = 3, TerritoryIndex = 10,
                HasExactEngineBreakdown = true,
                SettlementGain = new FimsDto { Food = 11f, Stability = -10f },
                OverallFims = new FimsDto { Food = 11f, Stability = -10f }
            };
            var failedHydration = new DistrictPlacementOptionDto
            {
                TileIndex = hex4.TileIndex, Column = 7, Row = 3, TerritoryIndex = 10,
                HasExactEngineBreakdown = true,
                BreakdownRequestStatus = "Failed",
                BreakdownFailureFlags = "NotValid",
                BreakdownDistrictGain = new FimsDto { Food = 99f }
            };

            Assert(!LiveMapDatabase.HasUsableEngineBreakdown(seatSafeRevealed) &&
                   LiveMapDatabase.HasSeatSafeComponentBreakdown(seatSafeRevealed),
                "Seat-safe component breakdown must be distinguished from legacy SettlementGain net-delta.");
            Assert(LiveMapDatabase.HasUsableEngineBreakdown(legacyNetDelta) &&
                   !LiveMapDatabase.HasSeatSafeComponentBreakdown(legacyNetDelta),
                "Legacy SettlementGain option must stay on HasUsableEngineBreakdown.");
            Assert(!LiveMapDatabase.HasSeatSafeComponentBreakdown(failedHydration),
                "Failed/invalid hydrated placement option must not pass HasSeatSafeComponentBreakdown.");

            var distItem = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Food",
                LocalizedName = "Farmers Quarter",
                Category = "District",
                IsAvailable = true,
                ProductionCost = 120f,
                ValidPlacementTileOrder = "EngineEvaluation",
                ValidPlacementTiles = new List<DistrictPlacementOptionDto> { seatSafeRevealed, legacyNetDelta, seatSafeHiddenResource }
            };
            var city = new SettlementCompleteState
            {
                SettlementGuid = 1001UL,
                Name = "Babylon",
                Status = "City",
                IsAbleToProduce = true,
                MainTerritoryIndex = 10,
                Districts = new List<DistrictCompleteState>
                {
                    new() { DefinitionName = "Extension_Base_Science", DistrictType = "Extension", TileIndex = hex1.TileIndex, Column = 4, Row = 3, Yields = new FimsDto { Science = 5f } }
                },
                AvailableConstructions = new List<AvailableConstructionDto> { distItem }
            };
            view.Settlements.Add(city);

            string survey = LiveMapDatabase.ExecuteMapCity(view, "1001", "Extension_Base_Food", compact: false);
            Assert(survey.Contains("Resource:Luxury01", StringComparison.Ordinal),
                $"Revealed BonusResource must appear in map_city placement survey even when SettlementGain is null:\n{survey}");
            Assert(!survey.Contains("Strategic06", StringComparison.Ordinal),
                $"Unrevealed BonusResource must NEVER leak in map_city placement survey:\n{survey}");
            Assert(survey.Contains("EngineComponents: DistrictGain:[F:+6, Stab:-10], DistrictSynergy:[F:+3], NeighbourSynergy:[I:+2]", StringComparison.Ordinal),
                $"Seat-safe component breakdown must render cleanly under EngineComponents:\n{survey}");
            Assert(survey.Contains("EngineNetDelta: [F:+11, Stab:-10]", StringComparison.Ordinal),
                $"Legacy net-delta tile must remain untouched:\n{survey}");

            string overbuildSeatSafe = LiveMapDatabase.FormatOverbuildLossForPlacementSurvey(seatSafeRevealed, city.Districts[0]);
            Assert(overbuildSeatSafe.Contains("DistrictGain:[F:+6, Stab:-10]", StringComparison.Ordinal) &&
                   !overbuildSeatSafe.Contains("NetDelta:", StringComparison.Ordinal),
                $"Seat-safe overbuild summary must use component breakdown, not NetDelta:\n{overbuildSeatSafe}");
            string overbuildLegacy = LiveMapDatabase.FormatOverbuildLossForPlacementSurvey(legacyNetDelta, city.Districts[0]);
            Assert(overbuildLegacy.Contains("NetDelta:[F:+11, Stab:-10]", StringComparison.Ordinal),
                $"Legacy overbuild summary must preserve NetDelta:\n{overbuildLegacy}");

            string citiesFull = EnginePanelInspector.InspectPanel(view, "cities", "1001:districts");
            Assert(citiesFull.Contains("DistrictGain:[F:+6, Stab:-10], DistrictSynergy:[F:+3], NeighbourSynergy:[I:+2]", StringComparison.Ordinal) &&
                   citiesFull.Contains("NetDelta:F:+11, Stab:-10", StringComparison.Ordinal),
                $"Full city build catalog must surface seat-safe component breakdown and preserve legacy NetDelta:\n{citiesFull}");

            string citiesCompact = EnginePanelInspector.InspectPanel(view, "cities", "1001:districts:compact");
            Assert(citiesCompact.Contains("DistrictGain:[F:+6, Stab:-10], DistrictSynergy:[F:+3], NeighbourSynergy:[I:+2]", StringComparison.Ordinal) &&
                   citiesCompact.Contains("[F:+11, Stab:-10]", StringComparison.Ordinal),
                $"Compact city build catalog must surface seat-safe component breakdown and preserve legacy NetDelta:\n{citiesCompact}");
        });

        run("R21-P0-B2B: HumanTooltipCalculator.RankDistrictPlacementTiles supports live seat-safe component breakdowns and rejects invalid/fogged tiles", () =>
        {
            var hexes = new Dictionary<int, HexTileCompleteState>();
            var opts = new List<DistrictPlacementOptionDto>();
            for (int i = 0; i < 4; i++)
            {
                var h = MakeLiveHex(10 + i, 5, 10);
                hexes[h.TileIndex] = h;
                opts.Add(new DistrictPlacementOptionDto
                {
                    TileIndex = h.TileIndex, Column = h.Column, Row = h.Row, TerritoryIndex = 10,
                    HasExactEngineBreakdown = true,
                    BreakdownRequestStatus = "Completed",
                    BreakdownFailureFlags = "None",
                    BreakdownDistrictGain = new FimsDto { Food = 5f + i, Stability = -10f },
                    SynergyOnDistrictGain = new FimsDto { Food = 2f },
                    SynergyOnNeighbourGain = new FimsDto { Industry = 3f }
                });
            }
            // Add invalid / fogged tiles that MUST be excluded
            var fogHex = MakeLiveHex(20, 5, 10);
            fogHex.VisibilityState = "ExploredFogged";
            hexes[fogHex.TileIndex] = fogHex;
            opts.Add(new DistrictPlacementOptionDto
            {
                TileIndex = fogHex.TileIndex, Column = 20, Row = 5, TerritoryIndex = 10,
                HasExactEngineBreakdown = true, BreakdownRequestStatus = "Completed", BreakdownFailureFlags = "None",
                BreakdownDistrictGain = new FimsDto { Food = 50f }
            });
            var badHex = MakeLiveHex(21, 5, 10);
            hexes[badHex.TileIndex] = badHex;
            opts.Add(new DistrictPlacementOptionDto
            {
                TileIndex = badHex.TileIndex, Column = 21, Row = 5, TerritoryIndex = 10,
                HasExactEngineBreakdown = true, BreakdownRequestStatus = "Completed", BreakdownFailureFlags = "Blocked",
                BreakdownDistrictGain = new FimsDto { Food = 80f }
            });

            var city = new SettlementCompleteState { SettlementGuid = 2002UL, Name = "Ur", Status = "City", MainTerritoryIndex = 10 };
            var item = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Food",
                ValidPlacementTileOrder = "EngineEvaluation",
                ValidPlacementTiles = opts
            };
            var terrs = new List<TerritoryCompleteState> { new() { TerritoryIndex = 10, OwnerEmpireIndex = 0, Claimed = true } };

            var ranked = HumanTooltipCalculator.RankDistrictPlacementTiles(city, item, hexes, 60, 36, true, topK: 2, territories: terrs);
            Assert(ranked.Count == 2 && ranked[0].TotalEligibleCount == 4 && ranked[0].OmittedCount == 2,
                $"Expected 2 returned of 4 eligible seat-safe tiles, got count={ranked.Count}, eligible={ranked.FirstOrDefault()?.TotalEligibleCount}.");
            Assert(ranked[0].NetFood == 7f && ranked[0].NetIndustry == 3f && ranked[0].StabilityDelta == -10f &&
                   ranked[0].NetScience == null && ranked[0].CompositeScore == null && ranked[0].ResultingStabilityTarget == null,
                "Seat-safe tooltip must sum provided components accurately, keep omitted channels null, and never fabricate CompositeScore/StabilityTarget.");
            Assert(ranked[0].FormattedTooltip.StartsWith("EngineComponents:", StringComparison.Ordinal) &&
                   ranked[1].FormattedTooltip.Contains("(+2 more; use map_city(cityId=\"2002\", previewItem=\"Extension_Base_Food\"))", StringComparison.Ordinal),
                $"Unexpected seat-safe tooltip formatting:\n[0]={ranked[0].FormattedTooltip}\n[1]={ranked[1].FormattedTooltip}");
        });

        run("R21-P0-B3: Pollution -1 sentinel cleanup to None (below L0) & strict non-fabricating ETA fallback", () =>
        {
            var view = BuildBaseView(seat: 0);
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 3001UL, Name = "CleanCity", Status = "City", MainTerritoryIndex = 10 });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 10, Name = "CleanTerr", OwnerEmpireIndex = 0, Claimed = true });
            view.Economy.GlobalPollutionStockExact = 0m;
            view.Economy.GlobalPollutionNetExact = 0m;

            var climate = new ClimateAndTimelineDto
            {
                TimelineDefinitionName = "Default",
                IsPollutionDisabled = false,
                AtmospherePollutionLevel = -1,
                HighestAtmospherePollutionLevelApplied = -1,
                WorldAtmospherePollutionStockExact = null,
                WorldAtmospherePollutionNetExact = 0m,
                NextAtmospherePollutionThresholdExact = 5000m,
                TurnsToNextAtmosphereThresholdExact = null
            };
            var relTerr = new ReligionBarriersAndTerritoriesDto
            {
                TerritoryFaithDetails = new List<TerritoryFaithDetailDto>
                {
                    new()
                    {
                        TerritoryIndex = 10,
                        LastPollutionLevelApplied = -1,
                        LivePollutionNetExact = 5m,
                        LivePollutionLevel = -1,
                        LivePollutionStatus = "Clean"
                    }
                }
            };
            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 85, SandboxFrame = 3100,
                ClimateAndTimeline = climate, ReligionBarriersAndTerritories = relTerr
            };

            string econMissingStock = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econMissingStock.Contains("None (below L0)", StringComparison.Ordinal) &&
                   !econMissingStock.Contains("L-1", StringComparison.Ordinal) &&
                   !econMissingStock.Contains("Level=`-1`", StringComparison.Ordinal) &&
                   econMissingStock.Contains("NativeETA=unknown", StringComparison.Ordinal) &&
                   !econMissingStock.Contains("no increase (net <= 0)", StringComparison.Ordinal),
                $"Missing stock must render None (below L0) and NativeETA=unknown (never fabricate net <= 0):\n{econMissingStock}");

            string lateClimateMissing = LateSocietyEconomyPanels.FormatClimateAndTimeline(view, climate);
            Assert(lateClimateMissing.Contains("Level=`None (below L0)`", StringComparison.Ordinal) &&
                   lateClimateMissing.Contains("HighestApplied=`None (below L0)`", StringComparison.Ordinal) &&
                   lateClimateMissing.Contains("TurnsToNextThreshold=`unknown`", StringComparison.Ordinal) &&
                   !lateClimateMissing.Contains("Level=`-1`", StringComparison.Ordinal) &&
                   !lateClimateMissing.Contains("HighestApplied=`-1`", StringComparison.Ordinal),
                $"Late climate panel must clean -1 sentinels and render unknown when stock is missing:\n{lateClimateMissing}");

            string lateRel = LateSocietyEconomyPanels.FormatReligionBarriersAndTerritories(view, relTerr, compactBaseline: false);
            Assert(lateRel.Contains("LastPollLevel=`None (below L0)`", StringComparison.Ordinal) &&
                   lateRel.Contains("LivePollLevel=`None (below L0)`", StringComparison.Ordinal) &&
                   !lateRel.Contains("LastPollLevel=`-1`", StringComparison.Ordinal) &&
                   !lateRel.Contains("LivePollLevel=`-1`", StringComparison.Ordinal),
                $"Territory pollution rows must clean -1 sentinels:\n{lateRel}");

            // Valid net <= 0 WITH Stock present -> no increase (net <= 0)
            climate.WorldAtmospherePollutionStockExact = 120m;
            climate.WorldAtmospherePollutionNetExact = 0m;
            string econNoInc = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econNoInc.Contains("no increase (net <= 0)", StringComparison.Ordinal),
                $"Valid stock + net <= 0 must report no increase (net <= 0):\n{econNoInc}");

            // Custom AtmospherePollutionLevelName wins over default None (below L0)
            climate.AtmospherePollutionLevelName = "Pristine Atmosphere";
            string econNamed = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econNamed.Contains("Pristine Atmosphere", StringComparison.Ordinal),
                $"Explicit AtmospherePollutionLevelName must be preserved:\n{econNamed}");

            // IsPollutionDisabled == true -> Pollution Disabled banner on economy summary & inactive (pollution disabled) on climate ETA
            climate.IsPollutionDisabled = true;
            string econDisabled = EnginePanelInspector.InspectPanel(view, "economy", null);
            string lateDisabled = LateSocietyEconomyPanels.FormatClimateAndTimeline(view, climate);
            Assert(econDisabled.Contains("Pollution Disabled in this match", StringComparison.Ordinal) &&
                   !econDisabled.Contains("no increase (net <= 0)", StringComparison.Ordinal) &&
                   lateDisabled.Contains("inactive (pollution disabled)", StringComparison.Ordinal),
                $"Disabled pollution must render disabled/inactive (never net <= 0):\n{econDisabled}\n{lateDisabled}");

            // Positive net with null ETA -> unknown (never net <= 0)
            climate.IsPollutionDisabled = false;
            climate.WorldAtmospherePollutionNetExact = 45m;
            climate.TurnsToNextAtmosphereThresholdExact = null;
            string econPosNull = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econPosNull.Contains("NativeETA=unknown", StringComparison.Ordinal) &&
                   !econPosNull.Contains("no increase (net <= 0)", StringComparison.Ordinal),
                $"Positive net with null ETA must render unknown:\n{econPosNull}");
        });

        run("R21-P1-B1: MetaEraEconomyExtractor populates NextCultureOptionDto.LegacyTraitEffects from L4 SimulationEventEffects cleanly", () =>
        {
            string meta = ReadRepoFile("src", "HumankindLLMBridge", "Extractors", "MetaEraEconomyExtractor.cs");
            Assert(meta.Contains("option.LegacyTraitEffects", StringComparison.Ordinal) &&
                   meta.Contains("trait.SimulationEventEffects", StringComparison.Ordinal) &&
                   meta.Contains("CivicChoiceNativeEffects.CollectEffectLines(trait.SimulationEventEffects", StringComparison.Ordinal) &&
                   !meta.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !meta.Contains("LocalEmpire", StringComparison.Ordinal),
                "MetaEraEconomyExtractor must populate NextCultureOptionDto.LegacyTraitEffects from L4 trait.SimulationEventEffects with zero EffectMapper/LocalEmpire.");
        });

        run("R21-P1-B2A: DefinitionInspector ZeroRender L1 radius, DLC/obsolete strategic filter & Bridge ambiguity contracts", () =>
        {
            string proj = ReadRepoFile("src", "HumankindLLMBridge", "DefinitionInspector.Projects.cs");
            Assert(proj.Contains("GetNationalProject", StringComparison.Ordinal) &&
                   proj.Contains("ExclusionRadius", StringComparison.Ordinal) &&
                   proj.Contains("IterationCountZero", StringComparison.Ordinal) &&
                   proj.Contains("ExecuteRpnDefintion", StringComparison.Ordinal) &&
                   proj.Contains("ComputeEmpireWideConstructionRadius", StringComparison.Ordinal) &&
                   proj.Contains("ProjectRadius.Invoke(null,new object[]{stage,viewer})", StringComparison.Ordinal) &&
                   !proj.Contains("LocalEmpire", StringComparison.Ordinal),
                "DefinitionInspector.Projects.cs must verify ZeroRender L1 radius via MajorEmpire.GetNationalProject / ExclusionRadius / IterationCountZero while keeping native Presentation path.");

            string ext = ReadRepoFile("src", "HumankindLLMBridge", "DefinitionInspector.Extended.cs");
            string aliases = ReadRepoFile("src", "HumankindLLMBridge", "DefinitionInspector.Aliases.cs");
            string insp = ReadRepoFile("src", "HumankindLLMBridge", "DefinitionInspector.cs");
            Assert(ext.Contains("c.IsScenarioObsolete || !IsSocietyDlcActive(c.DLCPrerequisite)", StringComparison.Ordinal),
                "TryResolveStrategicResource must filter scenario-obsolete and inactive-DLC constructibles.");
            Assert(ext.Contains("FailAmbiguous(", StringComparison.Ordinal) &&
                   ext.Contains("BuildStatusNotFoundMessage", StringComparison.Ordinal) &&
                   aliases.Contains("AmbiguousDefinition:", StringComparison.Ordinal) &&
                   aliases.Contains("DidYouMean:", StringComparison.Ordinal) &&
                   aliases.Contains("TryResolveResourceDefinitionNameFromL4", StringComparison.Ordinal) &&
                   insp.Contains("TryResolveResourceDefinitionNameFromL4", StringComparison.Ordinal),
                "DefinitionInspector Bridge files must wire FailAmbiguous (AmbiguousDefinition/DidYouMean) and L4 resource alias resolution.");
        });

        run("R21-P1-B2B: DefinitionInspectionSession & DefinitionInspectFormatter ambiguity error mapping, cross-domain rejection & L4 resource/status normalization", () =>
        {
            var view = BuildBaseView(seat: 0);
            view.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Luxury09", MapResourceName = "Resource09", LocalizedName = "Saffron", HasAppeared = true, IsDiscovered = true, IsStrategic = false });
            view.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Strategic07", MapResourceName = "ResourceOil", LocalizedName = "Oil", HasAppeared = false, IsStrategic = true });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 4001UL, Name = "Memphis", Status = "City", MainTerritoryIndex = 10,
                ActiveStatuses = new List<ActiveStatusDto>
                {
                    new() { DefinitionName = "Status_Settlement_Procession" },
                    new() { DefinitionName = "Status_City_Festival" },
                    new() { DefinitionName = "Status_Empire_Festival" }
                }
            });

            // 1. AmbiguousDefinition mapping without altering the 14 FailureReason codes
            Assert(DefinitionInspectionCodes.AllFailureReasons.Count == 14,
                "DefinitionInspectionCodes.AllFailureReasons must remain 14.");
            var ambDto = new DefinitionInspectionDto
            {
                Succeeded = false,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeStatus,
                DefinitionName = "Festival",
                FailureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound,
                Message = "AmbiguousDefinition: 'Festival' matched multiple StatusDefinition entries. DidYouMean: Status_City_Festival, Status_Empire_Festival."
            };
            var (ambCode, ambText) = DefinitionInspectFormatter.FormatFailure(ambDto, view);
            Assert(ambCode == "AmbiguousDefinition" && ambText.Contains("ERROR [AmbiguousDefinition]", StringComparison.Ordinal) &&
                   ambText.Contains("DidYouMean: Status_City_Festival, Status_Empire_Festival", StringComparison.Ordinal),
                $"Ambiguous failure must surface ERROR [AmbiguousDefinition]: code={ambCode}\n{ambText}");

            var plainNotFound = new DefinitionInspectionDto
            {
                Succeeded = false, DefinitionType = DefinitionInspectionCodes.DefinitionTypeStatus, DefinitionName = "NoSuchStatus",
                FailureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound, Message = "No matching StatusDefinition."
            };
            var (nfCode, _) = DefinitionInspectFormatter.FormatFailure(plainNotFound, view);
            Assert(nfCode == "DefinitionNotFound", $"Plain DefinitionNotFound must remain DefinitionNotFound, got {nfCode}.");

            // 2. Cross-domain swap rejection vs valid alias acceptance in DefinitionInspectionSession.MatchesRequest
            DefinitionInspectionDto MakeOk(string type, string name, string loc = "") => new()
            {
                Succeeded = true, ViewerEmpireIndex = 0, GameId = view.Meta.GameId, LoadId = view.Meta.LoadId,
                Turn = view.Meta.Turn, SandboxFrame = view.Meta.SandboxFrame, Source = DefinitionInspectionCodes.SourceEngine,
                DefinitionType = type, DefinitionName = name, LocalizedName = loc
            };
            Assert(!DefinitionInspectionSession.MatchesRequest(
                    new DefinitionInspectionRequestDto { DefinitionType = DefinitionInspectionCodes.DefinitionTypeStatus, DefinitionName = "Status_Unit_Stealth" },
                    MakeOk(DefinitionInspectionCodes.DefinitionTypeStatus, "Status_City_Stealth"), view),
                "MatchesRequest must reject cross-domain Status_Unit_* -> Status_City_* swap.");
            Assert(DefinitionInspectionSession.MatchesRequest(
                    new DefinitionInspectionRequestDto { DefinitionType = DefinitionInspectionCodes.DefinitionTypeStatus, DefinitionName = "Status_City_Procession" },
                    MakeOk(DefinitionInspectionCodes.DefinitionTypeStatus, "Status_Settlement_Procession"), view),
                "MatchesRequest must still accept City<->Settlement alias.");
            Assert(!DefinitionInspectionSession.MatchesRequest(
                    new DefinitionInspectionRequestDto { DefinitionType = DefinitionInspectionCodes.DefinitionTypeUnitAbility, DefinitionName = "BattleAbility_Charge" },
                    MakeOk(DefinitionInspectionCodes.DefinitionTypeUnitAbility, "UnitAbility_Charge"), view),
                "MatchesRequest must reject cross-domain BattleAbility_* -> UnitAbility_* swap.");
            Assert(!DefinitionInspectionSession.MatchesRequest(
                    new DefinitionInspectionRequestDto { DefinitionType = DefinitionInspectionCodes.DefinitionTypeTerrain, DefinitionName = "Biome_Temperate" },
                    MakeOk(DefinitionInspectionCodes.DefinitionTypeTerrain, "TerrainType_Temperate"), view),
                "MatchesRequest must reject cross-domain Biome_* -> TerrainType_* swap.");
            Assert(!DefinitionInspectionSession.MatchesRequest(
                    new DefinitionInspectionRequestDto { DefinitionType = DefinitionInspectionCodes.DefinitionTypeEra, DefinitionName = "Era1" },
                    MakeOk(DefinitionInspectionCodes.DefinitionTypeEra, "Era10"), view),
                "MatchesRequest must reject Era1 -> Era10 prefix collision.");
            Assert(DefinitionInspectionSession.MatchesRequest(
                    new DefinitionInspectionRequestDto { DefinitionType = DefinitionInspectionCodes.DefinitionTypeResource, DefinitionName = "Resource09" },
                    MakeOk(DefinitionInspectionCodes.DefinitionTypeResource, "Luxury09", "Saffron"), view),
                "MatchesRequest must accept revealed L4 MapResourceName -> Resource Name alias.");
            Assert(DefinitionInspectionSession.MatchesRequest(
                    new DefinitionInspectionRequestDto { DefinitionType = DefinitionInspectionCodes.DefinitionTypePollution, DefinitionName = "PollutionDefinition_Default" },
                    MakeOk(DefinitionInspectionCodes.DefinitionTypePollution, "Pollution_Default"), view),
                "MatchesRequest must accept PollutionDefinition_* canonical alias.");

            // 3. L4 resource & status client normalization anti-leak and anti-ambiguity
            Assert(DefinitionInspectFormatter.NormalizeResourceDefinitionName("Resource09", view) == "Luxury09",
                "Revealed L4 MapResourceName Resource09 must normalize to Luxury09.");
            Assert(DefinitionInspectFormatter.NormalizeResourceDefinitionName("ResourceOil", view) == "ResourceOil",
                "Unrevealed strategic MapResourceName must NOT be normalized from hidden ledger.");
            Assert(DefinitionInspectFormatter.NormalizeStatusDefinitionName("Status_City_Procession", view) == "Status_Settlement_Procession",
                "City->Settlement status alias must normalize when unique.");
            Assert(DefinitionInspectFormatter.NormalizeStatusDefinitionName("Status_Unit_Procession", view) == "Status_Unit_Procession",
                "Explicit Status_Unit_* must never cross-normalize to Status_Settlement_*.");
            Assert(DefinitionInspectFormatter.NormalizeStatusDefinitionName("Festival", view) == "Festival",
                "Ambiguous bare status name matching both Status_City_Festival and Status_Empire_Festival must stay unnormalized for engine ambiguity resolution.");
        });

        run("R21-P1-B3: Outpost (Camp) native queue presentation & Influence buyout parity", () =>
        {
            string ownQ = ReadRepoFile("src", "HumankindLLMBridge", "Extractors", "OwnQueuePresentation.cs");
            Assert(!ownQ.Contains("city.Status != \"City\"", StringComparison.Ordinal) &&
                   ownQ.Contains("SameQueue(", StringComparison.Ordinal),
                "OwnQueuePresentation must allow Camp queues through while retaining SameQueue() owner/GUID/frame check.");

            EmpireCompleteHumanView MakeCampView(string status, bool infAllowed, bool infAffordable, decimal infCost = 80m, int queueCount = 1)
            {
                var v = BuildBaseView(seat: 0);
                var camp = new SettlementCompleteState
                {
                    SettlementGuid = 5001UL, Name = "FrontierCamp", Status = status, MainTerritoryIndex = 10,
                    Population = 1
                };
                for (int i = 0; i < queueCount; i++)
                {
                    camp.ConstructionQueue.Add(new QueuedConstructionDto
                    {
                        QueueIndex = i,
                        ConstructionId = (ulong)(900 + i),
                        DefinitionName = "Extension_Base_Harbour",
                        FailureFlags = "None",
                        BuyoutMoneyExact = 200m,
                        Presentation = new QueuePresentationDto
                        {
                            FailureFlags = "None",
                            InitialPopulationAffordable = true,
                            InfluenceAllowed = infAllowed,
                            InfluenceAffordable = infAffordable,
                            InfluenceCostExact = infAllowed ? infCost : null
                        }
                    });
                }
                v.Settlements.Add(camp);
                return v;
            }

            GameActionCommandDto BuyoutCmd(string currency, int idx = 0) => new()
            {
                ActionType = "buyout_construction",
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["settlementGuid"] = "5001",
                    ["constructionIndex"] = idx.ToString(),
                    ["constructionId"] = (900 + idx).ToString(),
                    ["currency"] = currency
                }
            };

            string? okCampInf = SimulationOrderToolHandler.ValidateAgainstLiveState(BuyoutCmd("Influence"), MakeCampView("Camp", true, true));
            Assert(okCampInf == null, $"Camp Influence buyout with InfluenceAllowed=true & InfluenceAffordable=true must pass, got: {okCampInf}");

            string? shortInf = SimulationOrderToolHandler.ValidateAgainstLiveState(BuyoutCmd("Influence"), MakeCampView("Camp", true, false, 1500m));
            Assert(shortInf != null && shortInf.Contains("InsufficientInfluence", StringComparison.Ordinal),
                $"Camp Influence buyout with insufficient stock must return InsufficientInfluence, got: {shortInf}");

            string? notAllowedInf = SimulationOrderToolHandler.ValidateAgainstLiveState(BuyoutCmd("Influence"), MakeCampView("Camp", false, false));
            Assert(notAllowedInf != null && notAllowedInf.Contains("CannotBuyoutOutpost", StringComparison.Ordinal),
                $"Camp Influence buyout with InfluenceAllowed=false must return CannotBuyoutOutpost, got: {notAllowedInf}");

            string? campMoney = SimulationOrderToolHandler.ValidateAgainstLiveState(BuyoutCmd("Money"), MakeCampView("Camp", true, true));
            Assert(campMoney != null && campMoney.Contains("CannotBuyoutOutpost", StringComparison.Ordinal),
                $"Camp Money buyout must stay blocked with CannotBuyoutOutpost, got: {campMoney}");

            string? campPop = SimulationOrderToolHandler.ValidateAgainstLiveState(BuyoutCmd("Population"), MakeCampView("Camp", true, true));
            Assert(campPop != null && campPop.Contains("CannotBuyoutOutpost", StringComparison.Ordinal),
                $"Camp Population buyout must stay blocked with CannotBuyoutOutpost, got: {campPop}");

            string? campNonHead = SimulationOrderToolHandler.ValidateAgainstLiveState(BuyoutCmd("Influence", idx: 1), MakeCampView("Camp", true, true, queueCount: 2));
            Assert(campNonHead != null && campNonHead.Contains("CannotBuyoutOutpost", StringComparison.Ordinal),
                $"Camp non-head buyout must stay blocked with CannotBuyoutOutpost, got: {campNonHead}");

            string? beingSettled = SimulationOrderToolHandler.ValidateAgainstLiveState(BuyoutCmd("Influence"), MakeCampView("BeingSettled", true, true));
            Assert(beingSettled != null && beingSettled.Contains("CannotBuyoutOutpost", StringComparison.Ordinal),
                $"BeingSettled Influence buyout must stay blocked with CannotBuyoutOutpost, got: {beingSettled}");
        });

        run("R21-P2-B2 & P2-B3: CurrentRulesPanel.IsFinalEraReached timeline precedence & SettlementPromptSection (+N more) locked overflow", () =>
        {
            var view = BuildBaseView(seat: 0);
            var rules = new MatchRulesSnapshotDto { TimelineAndEras = new TimelineAndErasRulesDto { StartingEraIndex = 0, EndingEraIndex = 6 } };

            // Timeline reached even while EraStarsRequired > 0 -> MUST return true
            view.EraAndCulture.CurrentEraIndex = 6;
            view.EraAndCulture.EraStarsRequired = 7;
            string r1 = CurrentRulesPanel.Format(view, rules, null, null);
            Assert(r1.Contains("Era 6 (final era reached)", StringComparison.Ordinal),
                $"CurrentRulesPanel must report final era reached when CurrentEraIndex >= EndingEraIndex even if EraStarsRequired > 0:\n{r1}");

            // Below timeline even when EraStarsRequired == 0 -> MUST return false
            view.EraAndCulture.CurrentEraIndex = 5;
            view.EraAndCulture.EraStarsRequired = 0;
            string r2 = CurrentRulesPanel.Format(view, rules, null, null);
            Assert(!r2.Contains("(final era reached)", StringComparison.Ordinal),
                $"CurrentRulesPanel must NOT report final era reached when CurrentEraIndex < EndingEraIndex even if EraStarsRequired == 0:\n{r2}");

            // Fallback when timeline is null: uses EndGame EraLimit only if EraStarsRequired == 0
            view.EraAndCulture.CurrentEraIndex = 6;
            view.EraAndCulture.EraStarsRequired = 0;
            view.Meta.EndGame.Conditions.Add(new EndGameConditionDto { TypeName = "EraLimit", IsEnabled = true, IsHidden = false, EraLimit = 6 });
            string r3 = CurrentRulesPanel.Format(view, null, null, null);
            Assert(r3.Contains("Era 6 (final era reached)", StringComparison.Ordinal),
                $"Fallback EraLimit path must still report final era reached when timeline is absent and EraStarsRequired == 0:\n{r3}");
            view.EraAndCulture.EraStarsRequired = 7;
            string r4 = CurrentRulesPanel.Format(view, null, null, null);
            Assert(!r4.Contains("(final era reached)", StringComparison.Ordinal),
                $"Fallback path without timeline must still gate on EraStarsRequired == 0:\n{r4}");

            // P2-B3: single-city locked buy_territory list > 6 appends (+N more); <= 6 omits suffix
            var manuals = new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"));
            var pView = BuildBaseView(seat: 0);
            var city = new SettlementCompleteState { SettlementGuid = 6001UL, Name = "Thebes", Status = "City", MainTerritoryIndex = 10 };
            for (int t = 1; t <= 9; t++)
                city.PurchasableTerritories.Add(new BuyTerritoryOptionDto { TerritoryIndex = t, CanBuyNow = false, FailureFlags = "ActionLocked" });
            pView.Settlements.Add(city);
            var (prompt9, _, _) = TurnPromptAssembler.AssembleWithReport(pView, manuals, matchMaxTurns: 300);
            Assert(prompt9.Contains("Terr#1, Terr#2, Terr#3, Terr#4, Terr#5, Terr#6 (+3 more)", StringComparison.Ordinal),
                $"Single-city locked buy_territory list > 6 must append (+3 more):\n{prompt9}");

            city.PurchasableTerritories.RemoveRange(6, 3);
            var (prompt6, _, _) = TurnPromptAssembler.AssembleWithReport(pView, manuals, matchMaxTurns: 300);
            Assert(prompt6.Contains("Terr#1, Terr#2, Terr#3, Terr#4, Terr#5, Terr#6", StringComparison.Ordinal) &&
                   !prompt6.Contains("Terr#6 (+", StringComparison.Ordinal),
                $"Single-city locked buy_territory list == 6 must not emit (+N more) suffix.");
        });

        run("R21-Track2-Hygiene: Strict C# 7.3, line caps, zero LocalEmpire/EffectMapper leaks & zero new native constructors", () =>
        {
            string root = FindRepoRoot();
            string[] bridgeFiles =
            {
                "src/HumankindLLMBridge/CivicChoiceNativeEffects.cs",
                "src/HumankindLLMBridge/NativeDescriptorEffectFormatter.cs",
                "src/HumankindLLMBridge/CaptureDiagnostics.cs",
                "src/HumankindLLMBridge/Extractors/SocietyRead.cs",
                "src/HumankindLLMBridge/Extractors/StateExtractorCore.cs",
                "src/HumankindLLMBridge/SnapshotSyncHook.cs",
                "src/HumankindLLMBridge/DefinitionEffectCache.cs",
                "src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs",
                "src/HumankindLLMBridge/DefinitionInspector.Projects.cs",
                "src/HumankindLLMBridge/DefinitionInspector.Extended.cs",
                "src/HumankindLLMBridge/DefinitionInspector.Aliases.cs",
                "src/HumankindLLMBridge/DefinitionInspector.cs",
                "src/HumankindLLMBridge/Extractors/OwnQueuePresentation.cs"
            };
            string[] hostFiles =
            {
                "src/HumankindArena.CliHost/Map/MapCityLens.Yields.cs",
                "src/HumankindArena.CliHost/Map/MapCityLens.cs",
                "src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs",
                "src/HumankindArena.CliHost/HumanTooltipCalculator.cs",
                "src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.Pollution.cs",
                "src/HumankindArena.CliHost/Panels/LateSocietyEconomyPanels.cs",
                "src/HumankindArena.CliHost/Panels/LateSocietyEconomyPanels.Helpers.cs",
                "src/HumankindArena.CliHost/Panels/LateTelemetryInlineSummaries.cs",
                "src/HumankindArena.CliHost/Panels/CurrentRulesPanel.cs",
                "src/HumankindArena.CliHost/Prompts/Sections/SettlementPromptSection.cs",
                "src/HumankindArena.Orchestrator/Tools/DefinitionInspectionSession.cs",
                "src/HumankindArena.Orchestrator/Tools/DefinitionInspectFormatter.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Validators/SettlementAndEconomyValidator.cs",
                "src/HumankindArena.Orchestrator/Tests/Round21EffectsPlacementAndPurity20Tests.cs"
            };

            foreach (string rel in bridgeFiles.Concat(hostFiles))
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                int lines = File.ReadAllLines(full).Length;
                int cap = rel.EndsWith("/DefinitionInspector.cs", StringComparison.Ordinal) ? 850 : 980;
                Assert(lines <= cap, $"{rel} has {lines} lines (cap <= {cap}).");
            }

            var cs8SwitchExpr = new Regex(@"\bswitch\s*\{", RegexOptions.Compiled);
            var cs8Range = new Regex(@"\[\s*\^1\s*\]", RegexOptions.Compiled);
            var newNativeOrder = new Regex(@"\bnew\s+(?:Order|Request)[A-Z][A-Za-z0-9_]*\s*\(", RegexOptions.Compiled);
            var lineComment = new Regex(@"//[^\r\n]*", RegexOptions.Compiled);
            var blockComment = new Regex(@"/\*.*?\*/", RegexOptions.Singleline | RegexOptions.Compiled);
            foreach (string rel in bridgeFiles)
            {
                string raw = File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                string code = lineComment.Replace(blockComment.Replace(raw, string.Empty), string.Empty);
                Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                       !code.Contains("using var ", StringComparison.Ordinal) &&
                       !code.Contains("namespace HumankindLLMBridge;", StringComparison.Ordinal) &&
                       !cs8SwitchExpr.IsMatch(code) &&
                       !cs8Range.IsMatch(code),
                    $"{rel} contains forbidden C# 8+ syntax (Bridge must remain strict C# 7.3 / net472).");
                // StateExtractorCore.BuildOverview and SnapshotSyncHook.ResponseOverview copy the pre-existing
                // spectator GameOverviewDto.LocalEmpireIndex property (never read native game LocalEmpire);
                // every other Bridge file must contain zero LocalEmpire tokens.
                string localCheck = rel.EndsWith("/StateExtractorCore.cs", StringComparison.Ordinal)
                    ? code.Replace("LocalEmpireIndex = SpectatorController.LocalSeat()", string.Empty, StringComparison.Ordinal)
                    : rel.EndsWith("/SnapshotSyncHook.cs", StringComparison.Ordinal)
                        ? code.Replace("LocalEmpireIndex=g.LocalEmpireIndex", string.Empty, StringComparison.Ordinal)
                        : code;
                Assert(!localCheck.Contains("LocalEmpire", StringComparison.Ordinal),
                    $"{rel} must never reference LocalEmpire/LocalEmpireIndex/LocalEmpireInfo.");
                if (!rel.EndsWith("/DefinitionInspector.cs", StringComparison.Ordinal))
                    Assert(!code.Contains("EffectMapper", StringComparison.Ordinal),
                        $"{rel} must never reference EffectMapper.");
                Assert(!newNativeOrder.IsMatch(code),
                    $"{rel} must not construct new native Order*/Request* objects.");
            }
        });
    }
}
