using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static void RunDeepRound06BTests(Action<string, Action> run)
    {
        run("Round06B-1: LateTelemetryInlineSummaries status helpers expose exact DefinitionName, clarify TimedOut (expiring/inactive), and preserve legacy prefix contracts", () =>
        {
            Assert(LateTelemetryInlineSummaries.FormatActiveStatusState("TimedOut") == "TimedOut (expiring/inactive)" &&
                   LateTelemetryInlineSummaries.FormatActiveStatusState("Running") == "Running" &&
                   LateTelemetryInlineSummaries.FormatActiveStatusState("  ") == string.Empty &&
                   LateTelemetryInlineSummaries.FormatActiveStatusState(null) == string.Empty,
                "FormatActiveStatusState must clarify TimedOut as expiring/inactive while preserving active states and empty/null.");

            var supplied = new ActiveStatusDto
            {
                DefinitionName = "Status_Unit_StartedAlliedTerritory",
                LocalizedName = "Supplied",
                RemainingTurns = int.MaxValue,
                InitialDuration = int.MaxValue,
                TurnWhenApplied = 300,
                State = "Running"
            };
            var outlawTimedOut = new ActiveStatusDto
            {
                DefinitionName = "Status_Unit_Outlaw",
                LocalizedName = "Outlaw",
                RemainingTurns = 0,
                InitialDuration = 2,
                TurnWhenApplied = 354,
                State = "TimedOut"
            };
            var concealed = new ActiveStatusDto
            {
                DefinitionName = "Status_Unit_Invisible",
                LocalizedName = "Concealed",
                RemainingTurns = int.MaxValue,
                InitialDuration = int.MaxValue,
                TurnWhenApplied = 350,
                State = "Running"
            };
            var rawKeyStatus = new ActiveStatusDto
            {
                DefinitionName = "Status_Army_SpyHunted",
                LocalizedName = "%RawUnresolvedKey",
                CategoryName = "Negative",
                RemainingTurns = 2,
                InitialDuration = 4,
                TurnWhenApplied = 354,
                State = "Running"
            };

            string suppliedLine = LateTelemetryInlineSummaries.FormatActiveStatusDisplay(supplied);
            string outlawLine = LateTelemetryInlineSummaries.FormatActiveStatusDisplay(outlawTimedOut);
            string concealedLine = LateTelemetryInlineSummaries.FormatActiveStatusDisplay(concealed);
            string rawKeyLine = LateTelemetryInlineSummaries.FormatActiveStatusDisplay(rawKeyStatus);

            Assert(suppliedLine.Contains("Supplied (permanent, Applied=T300, State=Running)", StringComparison.Ordinal) &&
                   suppliedLine.Contains("[def=`Status_Unit_StartedAlliedTerritory`]", StringComparison.Ordinal) &&
                   outlawLine.Contains("Outlaw (0/2t, Applied=T354, State=TimedOut (expiring/inactive))", StringComparison.Ordinal) &&
                   outlawLine.Contains("[def=`Status_Unit_Outlaw`]", StringComparison.Ordinal) &&
                   concealedLine.Contains("Concealed (permanent, Applied=T350, State=Running) [def=`Status_Unit_Invisible`]", StringComparison.Ordinal) &&
                   !rawKeyLine.Contains("%RawUnresolvedKey", StringComparison.Ordinal) &&
                   rawKeyLine.Contains("Status_Army_SpyHunted", StringComparison.Ordinal),
                $"FormatActiveStatusDisplay mismatch:\n{suppliedLine}\n{outlawLine}\n{concealedLine}\n{rawKeyLine}");

            // Grouping key separates distinct DefinitionNames even when localized titles match.
            var concealedCol = new ActiveStatusDto
            {
                DefinitionName = "Status_UnitCollection_Invisible",
                LocalizedName = "Concealed",
                RemainingTurns = int.MaxValue,
                InitialDuration = int.MaxValue,
                State = "Running"
            };
            string keyUnit = LateTelemetryInlineSummaries.BuildActiveStatusGroupKey("Unit", new[] { concealed });
            string keyCol = LateTelemetryInlineSummaries.BuildActiveStatusGroupKey("Unit", new[] { concealedCol });
            Assert(keyUnit != keyCol,
                "BuildActiveStatusGroupKey must distinguish different DefinitionNames sharing the same UI title.");

            // Grouped formatting preserves exact DeepR2B/DeepR4A prefix while surfacing def=`...` and TimedOut clarity.
            string grpSupplied = LateTelemetryInlineSummaries.FormatGroupedActiveStatusLine(
                new[] { supplied }, 30, "Units", new[] { 8201UL, 8202UL, 8203UL, 8204UL, 8205UL, 8206UL });
            string grpTimedOut = LateTelemetryInlineSummaries.FormatGroupedActiveStatusLine(
                new[] { outlawTimedOut }, 6, "Units", new[] { 9001UL, 9002UL, 9003UL, 9004UL });
            Assert(grpSupplied.Contains("Supplied (permanent, State=Running): 30 Units", StringComparison.Ordinal) &&
                   grpSupplied.Contains("def=`Status_Unit_StartedAlliedTerritory`", StringComparison.Ordinal) &&
                   grpSupplied.Contains("8201, 8202, 8203, 8204, 8205, ...", StringComparison.Ordinal) &&
                   grpTimedOut.Contains("Outlaw (0/2t, State=TimedOut (expiring/inactive)): 6 Units", StringComparison.Ordinal) &&
                   grpTimedOut.Contains("def=`Status_Unit_Outlaw`", StringComparison.Ordinal),
                $"FormatGroupedActiveStatusLine mismatch:\n{grpSupplied}\n{grpTimedOut}");
        });

        run("Round06B-2: inspect_definition(status) resolves all-domain & display-title aliases, enforces seat isolation on hints, and matches session aliases safely", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.6.17";
            view.Meta.EmpireIndex = 1;
            view.Meta.Turn = 356;
            view.Meta.SandboxFrame = 1200;
            view.Meta.GameId = "t356-r6b";
            view.Meta.LoadId = "definition-test";
            view.Settlements[0].ActiveStatuses = new List<ActiveStatusDto>
            {
                new() { DefinitionName = "Status_City_Defiant", LocalizedName = "Defiant", RemainingTurns = 5, InitialDuration = 10, State = "Running" }
            };
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 1,
                OwnArmyStatuses = new List<EntityActiveStatusesDto>
                {
                    new()
                    {
                        EntityGuid = 5001UL, EntityKind = "Unit",
                        Statuses = new List<ActiveStatusDto>
                        {
                            new() { DefinitionName = "Status_Unit_Invisible", LocalizedName = "Concealed", RemainingTurns = int.MaxValue, State = "Running" },
                            new() { DefinitionName = "Status_Unit_StartedAlliedTerritory", LocalizedName = "Supplied", RemainingTurns = int.MaxValue, State = "Running" },
                            new() { DefinitionName = "Status_Unit_HostileTerritory", LocalizedName = "Hostile Territory", RemainingTurns = int.MaxValue, State = "Running" },
                            new() { DefinitionName = "Status_Unit_Outlaw", LocalizedName = "Outlaw", RemainingTurns = 0, InitialDuration = 2, State = "TimedOut" }
                        }
                    }
                }
            };

            Assert(DefinitionInspectFormatter.NormalizeStatusDefinitionName("Concealed", view) == "Status_Unit_Invisible" &&
                   DefinitionInspectFormatter.NormalizeStatusDefinitionName("Status_Concealed", view) == "Status_Unit_Invisible" &&
                   DefinitionInspectFormatter.NormalizeStatusDefinitionName("Supplied", view) == "Status_Unit_StartedAlliedTerritory" &&
                   DefinitionInspectFormatter.NormalizeStatusDefinitionName("Status_Supplied", view) == "Status_Unit_StartedAlliedTerritory" &&
                   DefinitionInspectFormatter.NormalizeStatusDefinitionName("Hostile Territory", view) == "Status_Unit_HostileTerritory" &&
                   DefinitionInspectFormatter.NormalizeStatusDefinitionName("Status_Outlaw", view) == "Status_Unit_Outlaw",
                "NormalizeStatusDefinitionName must resolve viewer's own unit/army display names and Status_<X> guesses.");

            // Seat-isolation check: cross-seat LateWarTelemetry must never leak into status normalization or hints.
            var foreignView = BuildBaseEra1View();
            foreignView.Meta.EmpireIndex = 1;
            foreignView.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 2,
                OwnArmyStatuses = view.LateWarTelemetry.OwnArmyStatuses
            };
            Assert(DefinitionInspectFormatter.NormalizeStatusDefinitionName("Concealed", foreignView) == "Concealed",
                "Mismatched LateWarTelemetry.ViewerEmpireIndex must never leak foreign status names.");

            // Failure hint must include both settlement AND army/unit/district domains (never settlement-only).
            var (code, failText) = DefinitionInspectFormatter.FormatFailure(new DefinitionInspectionDto
            {
                Succeeded = false,
                FailureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeStatus,
                DefinitionName = "Status_UnknownExample"
            }, view);
            Assert(code == DefinitionInspectionCodes.FailureReasonDefinitionNotFound &&
                   failText.Contains("Status_Unit_*", StringComparison.Ordinal) &&
                   failText.Contains("Status_Territory_*", StringComparison.Ordinal) &&
                   failText.Contains("Status_Empire_*", StringComparison.Ordinal) &&
                   failText.Contains("Active status DefinitionNames on your own settlements:", StringComparison.Ordinal) &&
                   failText.Contains("Active status DefinitionNames on your own armies/units/districts:", StringComparison.Ordinal) &&
                   failText.Contains("`Status_Unit_Invisible` (Concealed)", StringComparison.Ordinal) &&
                   failText.Contains("`Status_Unit_StartedAlliedTerritory` (Supplied)", StringComparison.Ordinal),
                $"Status DefinitionNotFound hint must list all domains plus viewer's own army/unit/district statuses:\n{failText}");

            // DefinitionInspectionSession.MatchesRequest accepts Bridge-resolved display titles & domain prefixes, rejects unrelated.
            DefinitionInspectionDto MakeStatusDto(string resolvedDef, string localizedTitle) => new()
            {
                Succeeded = true, ViewerEmpireIndex = 1, Turn = 356, SandboxFrame = 1200, GameId = "t356-r6b", LoadId = view.Meta.LoadId,
                Source = DefinitionInspectionCodes.SourceEngine,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeStatus,
                DefinitionName = resolvedDef, LocalizedName = localizedTitle
            };
            Assert(DefinitionInspectionSession.MatchesRequest(
                       new DefinitionInspectionRequestDto { DefinitionType = "status", DefinitionName = "Concealed" },
                       MakeStatusDto("Status_Unit_Invisible", "Concealed"), view) &&
                   DefinitionInspectionSession.MatchesRequest(
                       new DefinitionInspectionRequestDto { DefinitionType = "status", DefinitionName = "Status_Concealed" },
                       MakeStatusDto("Status_Unit_Invisible", "Concealed"), view) &&
                   DefinitionInspectionSession.MatchesRequest(
                       new DefinitionInspectionRequestDto { DefinitionType = "status", DefinitionName = "Status_Supplied" },
                       MakeStatusDto("Status_Unit_StartedAlliedTerritory", "Supplied"), view) &&
                   DefinitionInspectionSession.MatchesRequest(
                       new DefinitionInspectionRequestDto { DefinitionType = "status", DefinitionName = "Hostile Territory" },
                       MakeStatusDto("Status_Unit_HostileTerritory", "Hostile Territory"), view) &&
                   DefinitionInspectionSession.MatchesRequest(
                       new DefinitionInspectionRequestDto { DefinitionType = "status", DefinitionName = "Status_Outlaw" },
                       MakeStatusDto("Status_Unit_Outlaw", "Outlaw"), view) &&
                   !DefinitionInspectionSession.MatchesRequest(
                       new DefinitionInspectionRequestDto { DefinitionType = "status", DefinitionName = "Status_Concealed" },
                       MakeStatusDto("Status_City_Defiant", "Defiant"), view),
                "DefinitionInspectionSession.MatchesRequest must accept all-domain & display-title status resolutions and reject unrelated statuses.");
        });

        run("Round06B-3: district_props enriches identity header & 4-way fortification clarity, and built_districts uses unambiguous FortLevel", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 0;
            view.Meta.Turn = 356;
            view.Meta.SandboxFrame = 900;
            view.Meta.GameId = "g-r6b";
            view.Meta.LoadId = "l-r6b";
            var city = view.Settlements[0];
            city.SettlementGuid = 818UL;
            city.Name = "Assur";
            city.MainTerritoryIndex = 3;
            city.AttachedTerritoryIndices = new List<int> { 3, 5 };
            int mineTile = 14 * view.Meta.WorldWidth + 22;
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = mineTile, Column = 22, Row = 14, TerritoryIndex = 5, VisibilityState = "Visible" }
            };
            city.Districts = new List<DistrictCompleteState>
            {
                new()
                {
                    DistrictGuid = 30524UL,
                    DefinitionName = "Extension_Base_Strategic06",
                    LocalizedName = "Aluminium Mine",
                    DistrictType = "Extension",
                    Status = "Built",
                    Column = 22, Row = 14, TileIndex = mineTile,
                    IsMainBorough = false, IsFortified = true, FortificationLevel = 5
                },
                new()
                {
                    DistrictGuid = 30525UL,
                    DefinitionName = "Extension_Base_Food",
                    LocalizedName = "Farmers Quarter",
                    DistrictType = "Extension",
                    Status = "Built",
                    Column = 23, Row = 14, TileIndex = mineTile + 1,
                    IsMainBorough = false, IsFortified = false, FortificationLevel = 0
                }
            };

            string builtPanel = EnginePanelInspector.FormatBuiltDistrictsPanel(view, city);
            Assert(builtPanel.Contains("FortLevel=`5 (Fortified)`", StringComparison.Ordinal) &&
                   builtPanel.Contains("FortLevel=`0`", StringComparison.Ordinal) &&
                   !builtPanel.Contains("| Fort=`", StringComparison.Ordinal) &&
                   builtPanel.Contains("CombatFortificationBonus", StringComparison.Ordinal),
                $"built_districts must label FortLevel= (never ambiguous Fort=). Got:\n{builtPanel}");

            var propsResp = new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest
                {
                    Viewer = 0, GameId = "g-r6b", LoadId = "l-r6b", Turn = 356,
                    Kind = EmpirePreviewChecks.DistrictPropertiesKind,
                    SettlementGuid = 818UL, DistrictGuid = 30524UL
                },
                SandboxFrame = 901,
                Succeeded = true,
                RequestStatus = "Completed",
                DistrictProperties = new DistrictPropertiesPreviewDto
                {
                    SettlementGuid = 818UL, DistrictGuid = 30524UL,
                    DistrictDefinitionName = "Extension_Base_Strategic06",
                    DistrictStatus = "None", InactiveFlags = "None",
                    TileIndex = mineTile, Column = 22, Row = 14,
                    FoodNetExact = 0m, IndustryNetExact = 12m, MoneyNetExact = 4m,
                    ScienceNetExact = 0m, InfluenceNetExact = 0m, FaithNetExact = 0m,
                    PublicOrderNetExact = -10m, PollutionNetExact = 4m, PollutionHealingNetExact = 0m,
                    FortificationBonusExact = 0m, FortificationHealthRatioExact = 1m, StealthDetectionExact = 0m
                }
            };

            string propsText = NativeEmpirePreviewPanels.Format(view, propsResp);
            Assert(propsText.Contains("**Aluminium Mine** (`Extension_Base_Strategic06`)", StringComparison.Ordinal) &&
                   propsText.Contains("`(22,14)`", StringComparison.Ordinal) &&
                   propsText.Contains("Terr#5", StringComparison.Ordinal) &&
                   propsText.Contains("MainBorough=`False`", StringComparison.Ordinal) &&
                   propsText.Contains("WallFortificationLevel=`5` (IsFortified=`True`)", StringComparison.Ordinal) &&
                   propsText.Contains("CombatFortificationBonus=`0`", StringComparison.Ordinal) &&
                   propsText.Contains("FortificationHealthRatio=`1`", StringComparison.Ordinal) &&
                   propsText.Contains("Settlement.Fortification + District.FortificationBonus", StringComparison.Ordinal) &&
                   propsText.Contains("818:fortification:30524", StringComparison.Ordinal),
                $"district_props must enrich identity header and distinguish 4-way fortification numbers cleanly:\n{propsText}");

            // Unobserved district & unmapped multi-territory hex must stay unknown (never fabricate Terr# or MainBorough).
            city.Districts.Clear();
            view.Map.ExploredHexTiles.Clear();
            string unknownText = NativeEmpirePreviewPanels.Format(view, propsResp);
            Assert(unknownText.Contains("Terr#unknown", StringComparison.Ordinal) &&
                   unknownText.Contains("MainBorough=`unknown`", StringComparison.Ordinal) &&
                   unknownText.Contains("WallFortificationLevel=`unknown` (IsFortified=`unknown`)", StringComparison.Ordinal),
                $"Unobserved district/territory fields must render unknown without guessing:\n{unknownText}");
        });

        run("Round06B-4: cities/<cityId>:catalog prints honest count metadata without contradictory emitted=56 when showing 6 of 56", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.WorldWidth = 76;
            view.Meta.WorldHeight = 40;
            var city = view.Settlements[0];
            city.SettlementGuid = 818UL;
            city.Name = "Assur";
            city.MainTerritoryIndex = 3;
            city.AttachedTerritoryIndices = new List<int> { 3 };
            city.ConstructionQueue.Clear();
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>();
            var tiles56 = new List<DistrictPlacementOptionDto>(56);
            for (int i = 0; i < 56; i++)
            {
                int col = 5 + (i % 28), row = 10 + (i / 28);
                int ti = row * 76 + col;
                tiles56.Add(new DistrictPlacementOptionDto { TileIndex = ti, Column = col, Row = row, TerritoryIndex = 3, RawTileFims = new FimsDto { Industry = 2f } });
                view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = ti, Column = col, Row = row, TerritoryIndex = 3, TerrainType = "Grassland", VisibilityState = "Visible" });
            }
            city.AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter", Category = "Extension",
                    IsAvailable = true, FailureFlags = "None", ProductionCost = 200f,
                    ValidPlacementTiles = tiles56, ValidPlacementTilesTotalCount = 56,
                    ValidPlacementTilesTruncated = false, ValidPlacementTilesLimit = 64,
                    ValidPlacementTileOrder = "EngineTerritoryOrder"
                },
                new()
                {
                    DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", Category = "Extension",
                    IsAvailable = true, FailureFlags = "None", ProductionCost = 200f,
                    ValidPlacementTiles = tiles56, ValidPlacementTilesTotalCount = 120,
                    ValidPlacementTilesTruncated = true, ValidPlacementTilesLimit = 64,
                    ValidPlacementTileOrder = "EngineTerritoryOrder"
                }
            };

            string catalog = EnginePanelInspector.FormatCitySelectableBuildMenu(city, view, maxCandidatesPerDistrict: 6, categoryFilter: "catalog");
            Assert(catalog.Contains("showing 6 of 56 total; engineValidTotal=`56`, all `56` available via `map_city` (snapshotTruncated=False)", StringComparison.Ordinal) &&
                   !catalog.Contains("emitted=`56`", StringComparison.Ordinal) &&
                   catalog.Contains("showing 6 of 56 total; engineValidTotal=`120`, snapshotHas=`56` (snapshotTruncated=True, cap `64`; full list via `map_city`)", StringComparison.Ordinal),
                $"Catalog placement count metadata must never emit contradictory emitted=56 right after showing 6 of 56:\n{catalog}");
        });

        run("Round06B-5: Bridge & Client source contracts (all-domain status resolution, zero EffectMapper/LocalEmpire leaks, strict file line caps)", () =>
        {
            string inspRaw = V065Source("src/HumankindLLMBridge/DefinitionInspector.cs");
            string inspCode = StripCSharpComments(inspRaw);
            string extRaw = V065Source("src/HumankindLLMBridge/DefinitionInspector.Extended.cs");
            string extCode = StripCSharpComments(extRaw);
            string lateWarRaw = V065Source("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs");

            Assert(inspCode.Contains("BuildStatusNotFoundMessage(", StringComparison.Ordinal) &&
                   inspCode.Contains("ResolveStatusLocalizedTitle(", StringComparison.Ordinal) &&
                   inspCode.Contains("AddStatusStaticDescriptorOperations(", StringComparison.Ordinal) &&
                   inspCode.Contains("AddStatusMetadataGroup(", StringComparison.Ordinal) &&
                   !inspCode.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                "DefinitionInspector.cs must wire all-domain status title, metadata, static descriptor fallback, and domain-diverse not-found suggestions with zero LocalEmpire.");

            foreach (string token in new[]
                     {
                         "Databases.GetDatabase<StatusDefinition>(false)",
                         "FindInDatabase<StatusCategory>",
                         "ResolveStatusLocalizedTitle",
                         "ResolveStatusDefinitionNameDynamic",
                         "AddStatusMetadataGroup",
                         "BuildStatusNotFoundMessage",
                         "ExtractStatusDomain",
                         "Status_Unit_",
                         "Status_UnitCollection_",
                         "Status_Territory_",
                         "Status_Empire_"
                     })
            {
                Assert(extCode.Contains(token, StringComparison.Ordinal),
                    $"DefinitionInspector.Extended.cs must contain `{token}`.");
            }
            Assert(!extRaw.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !extRaw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                "DefinitionInspector.Extended.cs must contain ZERO EffectMapper or LocalEmpire tokens anywhere.");
            Assert(!lateWarRaw.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !lateWarRaw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !lateWarRaw.Contains("DefinitionInspector", StringComparison.Ordinal),
                "LateWarTelemetryExtractor.cs must contain ZERO EffectMapper, LocalEmpire, or DefinitionInspector tokens.");

            (string RelPath, int Cap)[] caps =
            {
                ("src/HumankindLLMBridge/DefinitionInspector.cs", 850),
                ("src/HumankindLLMBridge/DefinitionInspector.Extended.cs", 980),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs", 800),
                ("src/HumankindArena.CliHost/Panels/LateTelemetryInlineSummaries.cs", 980),
                ("src/HumankindArena.CliHost/Panels/NativeEmpirePreviewPanels.Extended.cs", 900),
                ("src/HumankindArena.CliHost/Panels/SettlementBuiltDistrictsPanel.cs", 980),
                ("src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/DefinitionInspectionSession.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/DefinitionInspectFormatter.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound06BStatusAndDistrictClarityTests.cs", 980)
            };
            foreach (var (rel, cap) in caps)
            {
                Assert(V065FileExists(rel), $"Missing Round 6B file: {rel}");
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (cap {cap}).");
            }
        });
    }
}
