using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunDeepRound03DDistrictOverbuildAndPolishTests(Action<string, Action> Run)
    {
        RunDistrictIdentity51Tests(Run);
        Run("DeepR3D-1: DefinitionInspectFormatter.SimpleLines eliminates int-vs-float duplicate keys while preserving distinct keys, PureCity17 semantics & pollution alias normalization", () =>
        {
            var group = new DefinitionEffectGroupDto
            {
                Context = "UnitStats",
                SimpleEffectLines = new List<string>
                {
                    "HitPoints: 100",
                    "BaseStrength: 73",
                    "<b>CombatStrength</b>: 73",
                    "IsAir: true",
                    "AttackRange: 0"
                },
                NumericValues = new Dictionary<string, decimal?>
                {
                    ["HitPoints"] = 100.0m,
                    ["BaseStrength"] = 73.0m,
                    ["CombatStrength"] = 73.0m,
                    ["AttackRange"] = 0.0m,
                    ["StealthMax"] = 20.0m,
                    ["LandSpeed"] = 0m,
                    ["VisionRange"] = null
                },
                BooleanValues = new Dictionary<string, bool>
                {
                    ["IsAir"] = true,
                    ["IsNaval"] = false
                }
            };

            var lines = DefinitionInspectFormatter.SimpleLines(group, clip: false);
            Assert(lines.Count(l => l.StartsWith("HitPoints:", StringComparison.OrdinalIgnoreCase)) == 1 &&
                   lines.Count(l => l.StartsWith("BaseStrength:", StringComparison.OrdinalIgnoreCase)) == 1 &&
                   lines.Count(l => l.StartsWith("CombatStrength:", StringComparison.OrdinalIgnoreCase)) == 1 &&
                   lines.Count(l => l.StartsWith("AttackRange:", StringComparison.OrdinalIgnoreCase)) == 1 &&
                   lines.Count(l => l.StartsWith("IsAir:", StringComparison.OrdinalIgnoreCase)) == 1,
                $"Duplicate int-vs-float / boolean keys must be suppressed:\n{string.Join("\n", lines)}");
            Assert(lines.Contains("HitPoints: 100") &&
                   !lines.Contains("HitPoints: 100.0") &&
                   lines.Contains("StealthMax: 20.0") &&
                   lines.Contains("LandSpeed: 0") &&
                   lines.Contains("VisionRange: Unknown") &&
                   lines.Contains("IsNaval: false"),
                $"Distinct keys, zero, false, and null/Unknown must be preserved:\n{string.Join("\n", lines)}");

            // PureCity17-style CityGains + separate Boolean/Numeric keys stay intact.
            var cityGainGroup = new DefinitionEffectGroupDto
            {
                SimpleEffectLines = new List<string> { "local" },
                CityGains = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "local", GainExact = 0.001m, BaseValueCode = 0, TerritoryIndex = 7 }
                },
                NumericValues = new Dictionary<string, decimal?> { ["HitPoints"] = 0m, ["AttackRange"] = null },
                BooleanValues = new Dictionary<string, bool> { ["IsNaval"] = false }
            };
            var cgLines = DefinitionInspectFormatter.SimpleLines(cityGainGroup, clip: false);
            Assert(cgLines.Any(l => l.Contains("Terr#7 local", StringComparison.Ordinal) && l.Contains("0.001", StringComparison.Ordinal)) &&
                   cgLines.Contains("HitPoints: 0") &&
                   cgLines.Contains("AttackRange: Unknown") &&
                   cgLines.Contains("IsNaval: false"),
                $"CityGains + distinct structured values regression:\n{string.Join("\n", cgLines)}");

            // Pollution aliases normalize to canonical "default" so DefinitionInspectionSession.MatchesRequest accepts live active definition names.
            var view = Batch2BaseView(0);
            view.Meta.BridgeVersion = "0.6.17";
            view.Meta.Turn = 356;
            view.Meta.SandboxFrame = 900;
            view.Meta.GameId = "t356-pol";
            view.Meta.LoadId = "definition-test";
            foreach (string alias in new[] { "GlobalPollution", "Pollution_Default", "current", "default", "Pollution" })
            {
                var (req, err, code) = DefinitionInspectFormatter.BuildInspectionRequest(
                    new Dictionary<string, string> { ["definitionType"] = "pollution", ["definitionName"] = alias }, view);
                Assert(req != null && err == null && code.Length == 0, $"Pollution alias `{alias}` failed request build: {err}");
                var dto = new DefinitionInspectionDto
                {
                    Succeeded = true, ViewerEmpireIndex = 0, Turn = 356, SandboxFrame = 900, GameId = "t356-pol", LoadId = view.Meta.LoadId,
                    Source = DefinitionInspectionCodes.SourceEngine,
                    DefinitionType = DefinitionInspectionCodes.DefinitionTypePollution,
                    DefinitionName = "PollutionDefinition_Disabled"
                };
                Assert(DefinitionInspectionSession.MatchesRequest(req!, dto, view),
                    $"DefinitionInspectionSession.MatchesRequest must accept active match pollution definition for alias `{alias}`.");
            }
        });

        Run("DeepR3D-2: DefinitionInspector.Extended pollution resolver supports GlobalPollution/Pollution_Default/default/current and lists live DB names on DefinitionNotFound", () =>
        {
            string extCode = StripCSharpComments(V065Code("src/HumankindLLMBridge/DefinitionInspector.Extended.cs"));
            string extRaw = V065Source("src/HumankindLLMBridge/DefinitionInspector.Extended.cs");
            foreach (string token in new[]
                     {
                         "\"GlobalPollution\"", "\"Pollution_Default\"", "\"current\"", "\"default\"", "\"pollution\"",
                         "Resolved active match pollution definition:",
                         "Available live PollutionDefinition names:",
                         "Databases.GetDatabase<PollutionDefinition>(false)"
                     })
            {
                Assert(extRaw.Contains(token, StringComparison.Ordinal),
                    $"DefinitionInspector.Extended.cs must contain `{token}`.");
            }
            Assert(!extCode.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !extCode.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                "DefinitionInspector.Extended.cs must contain ZERO EffectMapper or LocalEmpire references.");
        });

        Run("DeepR3D-3: LateWarTelemetryPanels compacts >= 6 foreign districts in default late_war while keeping < 6 fixtures and late_war:fortifications / late_war:city verbatim", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.Turn = 356;
            view.Settlements = new List<SettlementCompleteState>
            {
                new() { SettlementGuid = 4100UL, Name = "Assur", Status = "City", MainTerritoryIndex = 1 }
            };

            List<DistrictCombatDetailDto> BuildDistricts(int foreignCount, int foreignCities)
            {
                var list = new List<DistrictCombatDetailDto>
                {
                    new()
                    {
                        SettlementGuid = 4100UL, DistrictGuid = 4200UL, TileIndex = 120,
                        FortificationHealthRatioExact = 0.75m, FortificationBonusExact = 15m,
                        AntiAirCombatStrengthExact = 70m, BombardmentDamageMultiplierExact = 1m,
                        HasTrainStation = true, AllowsShipping = false, IsHolySite = false, IsOwnedByViewer = true
                    }
                };
                for (int i = 0; i < foreignCount; i++)
                {
                    ulong fCity = (ulong)(9001 + (i % foreignCities));
                    list.Add(new DistrictCombatDetailDto
                    {
                        SettlementGuid = fCity, DistrictGuid = (ulong)(9500 + i), TileIndex = 500 + i,
                        FortificationHealthRatioExact = 1m, FortificationBonusExact = 20m,
                        AntiAirCombatStrengthExact = 0m, BombardmentDamageMultiplierExact = 1m,
                        HasTrainStation = false, AllowsShipping = false, IsHolySite = false, IsOwnedByViewer = false
                    });
                }
                return list;
            }

            // (a) >= 6 foreign districts -> rolled up concisely in default late_war, own district still printed, sub-views stay full.
            var bigData = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 356, SandboxFrame = 200,
                DistrictCombatDetails = BuildDistricts(foreignCount: 12, foreignCities: 3)
            };
            var sbCompact = new StringBuilder();
            LateWarTelemetryPanels.AppendCompactLateWarDetails(sbCompact, view, bigData);
            string compact = sbCompact.ToString();
            Assert(compact.Contains("District `4200`", StringComparison.Ordinal) &&
                   compact.Contains("**Foreign fortified/special districts (12 across 3 cities)**:", StringComparison.Ordinal) &&
                   compact.Contains("cityId=9001 (4)", StringComparison.Ordinal) &&
                   compact.Contains("cityId=9002 (4)", StringComparison.Ordinal) &&
                   compact.Contains("cityId=9003 (4)", StringComparison.Ordinal) &&
                   compact.Contains("late_war:fortifications", StringComparison.Ordinal) &&
                   compact.Contains("late_war:city:<cityId>", StringComparison.Ordinal) &&
                   !compact.Contains("District `9500`", StringComparison.Ordinal) &&
                   !compact.Contains("District `9511`", StringComparison.Ordinal),
                $"Compact default late_war must roll up >=6 foreign districts while keeping own districts:\n{compact}");

            var sbFullFort = new StringBuilder();
            LateWarTelemetryPanels.AppendFullLateWarSubView(sbFullFort, view, bigData, "fortifications");
            string fullFort = sbFullFort.ToString();
            Assert(fullFort.Contains("District `9500`", StringComparison.Ordinal) &&
                   fullFort.Contains("District `9511`", StringComparison.Ordinal) &&
                   !fullFort.Contains("Foreign fortified/special districts (", StringComparison.Ordinal),
                $"late_war:fortifications must print all foreign districts verbatim:\n{fullFort}");

            var sbForeignCity = new StringBuilder();
            LateWarTelemetryPanels.AppendFullLateWarSubView(sbForeignCity, view, bigData, "city", 9001UL);
            string foreignCityText = sbForeignCity.ToString();
            Assert(foreignCityText.Contains("District `9500`", StringComparison.Ordinal) &&
                   foreignCityText.Contains("District `9509`", StringComparison.Ordinal),
                $"late_war:city:<foreignCityId> must print that city's districts verbatim:\n{foreignCityText}");

            // (b) < 6 foreign districts -> kept verbatim even when total DistrictCombatDetails > 3.
            var smallData = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 356, SandboxFrame = 200,
                DistrictCombatDetails = BuildDistricts(foreignCount: 5, foreignCities: 2)
            };
            var sbSmall = new StringBuilder();
            LateWarTelemetryPanels.AppendCompactLateWarDetails(sbSmall, view, smallData);
            string smallText = sbSmall.ToString();
            Assert(smallText.Contains("District `4200`", StringComparison.Ordinal) &&
                   smallText.Contains("District `9500`", StringComparison.Ordinal) &&
                   smallText.Contains("District `9504`", StringComparison.Ordinal) &&
                   !smallText.Contains("Foreign fortified/special districts (", StringComparison.Ordinal),
                $"<6 foreign districts must remain verbatim:\n{smallText}");
        });

        Run("DeepR3D-4: DistrictPropertiesPreviewDto checks, <cityId>:district_props:<districtId> routing, formatting, and UnknownPropertyName Best display-title match pointer", () =>
        {
            var freshDist = new DistrictPropertiesPreviewDto();
            Assert(freshDist.SettlementGuid == 0UL && freshDist.DistrictGuid == 0UL &&
                   freshDist.DistrictDefinitionName == null && freshDist.DistrictStatus == null &&
                   freshDist.InactiveFlags == null && freshDist.TileIndex == null &&
                   freshDist.Column == null && freshDist.Row == null &&
                   freshDist.FoodNetExact == null && freshDist.IndustryNetExact == null &&
                   freshDist.MoneyNetExact == null && freshDist.ScienceNetExact == null &&
                   freshDist.InfluenceNetExact == null && freshDist.FaithNetExact == null &&
                   freshDist.PublicOrderNetExact == null && freshDist.PollutionNetExact == null &&
                   freshDist.PollutionHealingNetExact == null && freshDist.FortificationBonusExact == null &&
                   freshDist.FortificationHealthRatioExact == null && freshDist.StealthDetectionExact == null,
                "DistrictPropertiesPreviewDto nullable fields must default strictly to null.");
            Assert(new PropertyBreakdownPreviewDto().TopMatchedDisplayTitle == null,
                "PropertyBreakdownPreviewDto.TopMatchedDisplayTitle must default strictly to null.");

            // Selector parsing & rejection.
            foreach (string tab in new[] { "cities", "settlements" })
            {
                Assert(LiveEmpirePreviewPanel.TryParseSelector(tab, "101:district_props:201", out var reqParsed) &&
                       reqParsed != null && reqParsed.Kind == EmpirePreviewChecks.DistrictPropertiesKind &&
                       reqParsed.SettlementGuid == 101UL && reqParsed.DistrictGuid == 201UL,
                    $"Selector {tab}/101:district_props:201 must parse.");
            }
            foreach (var (tab, sel) in new[]
                     {
                         ("cities", "0:district_props:201"),
                         ("cities", "101:district_props:0"),
                         ("cities", "101:district_props:abc"),
                         ("cities", "101:district_props"),
                         ("military", "101:district_props:201"),
                         ("economy", "101:district_props:201")
                     })
            {
                Assert(!LiveEmpirePreviewPanel.TryParseSelector(tab, sel, out var bad) && bad == null,
                    $"Invalid district_props selector ({tab}, {sel}) must be rejected.");
            }

            const int seat = 1, turn = 356, frame = 950;
            const ulong ownEmpire = 77UL, ownCity = 101UL, ownDistrict = 201UL, foreignCity = 999UL, foreignDistrict = 998UL;
            const string gameId = "g-3d", loadId = "l-3d";

            EmpireCompleteHumanView MakeView(int f) => new()
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = seat, EmpireGuid = ownEmpire, NumberOfMajorEmpires = 4,
                    GameId = gameId, LoadId = loadId, Turn = turn, SandboxFrame = f, IsAlive = true
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new()
                    {
                        SettlementGuid = ownCity, Name = "Burusa", Status = "City", MainTerritoryIndex = 3,
                        Districts = new List<DistrictCompleteState>
                        {
                            new() { DistrictGuid = ownDistrict, DefinitionName = "Extension_Base_Industry", TileIndex = 42, Column = 4, Row = 2 }
                        }
                    }
                },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredTerritories = new List<TerritoryCompleteState>
                    {
                        new() { TerritoryIndex = 8, OwnerEmpireIndex = 2, SettlementGuid = foreignCity }
                    },
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new() { TileIndex = 80, Column = 8, Row = 0, TerritoryIndex = 8, VisibilityState = "LiveVisible", VisibleDistrictGuid = foreignDistrict }
                    }
                }
            };

            var before = MakeView(frame);
            var after = MakeView(frame + 1);
            var ownReq = new NativeEmpireQueryRequest
            {
                Viewer = seat, GameId = gameId, LoadId = loadId, Turn = turn,
                Kind = EmpirePreviewChecks.DistrictPropertiesKind,
                SettlementGuid = ownCity, DistrictGuid = ownDistrict
            };
            Assert(EmpirePreviewChecks.CanQuery(before, ownReq), "Own settlement/district must pass CanQuery.");

            // Strictly own-only: even a LiveVisible foreign district must be rejected!
            var foreignReq = new NativeEmpireQueryRequest
            {
                Viewer = seat, GameId = gameId, LoadId = loadId, Turn = turn,
                Kind = EmpirePreviewChecks.DistrictPropertiesKind,
                SettlementGuid = foreignCity, DistrictGuid = foreignDistrict
            };
            Assert(!EmpirePreviewChecks.CanQuery(before, foreignReq), "Foreign district (even LiveVisible) must fail CanQuery.");

            var wrongDistrictReq = new NativeEmpireQueryRequest
            {
                Viewer = seat, GameId = gameId, LoadId = loadId, Turn = turn,
                Kind = EmpirePreviewChecks.DistrictPropertiesKind,
                SettlementGuid = ownCity, DistrictGuid = foreignDistrict
            };
            Assert(!EmpirePreviewChecks.CanQuery(before, wrongDistrictReq), "Non-member district on complete own settlement must fail CanQuery.");

            // A native counter is not evidence for a different district identifier.
            var truncatedView = MakeView(frame);
            truncatedView.Settlements[0].OwnDistrictsTotalCount = 5;
            Assert(!EmpirePreviewChecks.CanQuery(truncatedView, wrongDistrictReq) &&
                EmpirePreviewChecks.CanQuery(truncatedView, ownReq),
                "An independent built count must neither grant unknown membership nor hide the listed district.");

            NativeEmpireQueryResponse ValidResp(NativeEmpireQueryRequest q) => new()
            {
                Selection = q, SandboxFrame = frame + 1, Succeeded = true, RequestStatus = "Completed",
                DistrictProperties = new DistrictPropertiesPreviewDto
                {
                    SettlementGuid = ownCity, DistrictGuid = ownDistrict,
                    DistrictDefinitionName = "Extension_Base_Industry",
                    DistrictStatus = "None", InactiveFlags = "None",
                    TileIndex = 42, Column = 4, Row = 2,
                    FoodNetExact = 0m, IndustryNetExact = 18m, MoneyNetExact = 0m, ScienceNetExact = null,
                    InfluenceNetExact = 0m, FaithNetExact = 0m,
                    PublicOrderNetExact = -10m, PollutionNetExact = 6m, PollutionHealingNetExact = 0m,
                    FortificationBonusExact = 0m, FortificationHealthRatioExact = 1m, StealthDetectionExact = 0m
                }
            };

            Assert(EmpirePreviewChecks.SafeResponse(before, after, ownReq, ValidResp(ownReq)),
                "Valid own DistrictProperties response must pass SafeResponse.");

            // Reject foreign/tampered/cross-payload/bad-coords responses.
            var crossPayload = ValidResp(ownReq);
            crossPayload.FortificationBreakdown = new FortificationBreakdownPreviewDto();
            Assert(!EmpirePreviewChecks.SafeResponse(before, after, ownReq, crossPayload), "Cross-payload leak must fail SafeResponse.");

            var badTile = ValidResp(ownReq);
            badTile.DistrictProperties.TileIndex = -1;
            Assert(!EmpirePreviewChecks.SafeResponse(before, after, ownReq, badTile), "Negative TileIndex must fail SafeResponse.");

            // End-to-end LiveEmpirePreviewPanel.ReadAsync + NativeEmpirePreviewPanels formatting (0 & negative vs null/unknown).
            var distOutcome = LiveEmpirePreviewPanel.ReadAsync(
                before, seat, turn, "cities", "101:district_props:201", null,
                (q, _, _) => Task.FromResult<NativeEmpireQueryResponse?>(ValidResp(q)),
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(distOutcome.Succeeded &&
                   distOutcome.Feedback.Contains("## District Properties: Burusa (`cityId=101`) / `districtId=201`", StringComparison.Ordinal) &&
                   distOutcome.Feedback.Contains("Definition=`Extension_Base_Industry`", StringComparison.Ordinal) &&
                   distOutcome.Feedback.Contains("`(4,2)` (TileIndex=`42`)", StringComparison.Ordinal) &&
                   distOutcome.Feedback.Contains("Food=`0`", StringComparison.Ordinal) &&
                   distOutcome.Feedback.Contains("Industry=`+18`", StringComparison.Ordinal) &&
                   distOutcome.Feedback.Contains("Science=`unknown`", StringComparison.Ordinal) &&
                   distOutcome.Feedback.Contains("PublicOrderNet=`-10`", StringComparison.Ordinal) &&
                   distOutcome.Feedback.Contains("PollutionNet=`+6`", StringComparison.Ordinal) &&
                   distOutcome.Feedback.Contains("FortificationBonus=`0`", StringComparison.Ordinal) &&
                   distOutcome.Feedback.Contains("FortificationHealthRatio=`1`", StringComparison.Ordinal),
                $"DistrictProperties formatted output mismatch:\n{distOutcome.Feedback}");

            // UnknownPropertyName Best display-title match pointer (preserving Cycle5B-3 & DeepR2A-2 ordering).
            var unknownOutcome = LiveEmpirePreviewPanel.ReadAsync(
                before, seat, turn, "cities", "101:prop:Stability", null,
                (q, _, _) => Task.FromResult<NativeEmpireQueryResponse?>(new NativeEmpireQueryResponse
                {
                    Selection = q, SandboxFrame = frame + 1, Succeeded = false,
                    RequestStatus = EmpirePreviewChecks.UnknownPropertyNameStatus,
                    PropertyBreakdown = new PropertyBreakdownPreviewDto
                    {
                        EntityGuid = ownCity, PropertyName = "Stability",
                        TopMatchedDisplayTitle = "Stability",
                        AvailablePropertyNames = new List<string> { "PublicOrderTarget", "PublicOrderCurrent", "Population" }
                    }
                }),
                CancellationToken.None).GetAwaiter().GetResult();
            int idxTarget = unknownOutcome.Feedback.IndexOf("`PublicOrderTarget`", StringComparison.Ordinal);
            int idxCurrent = unknownOutcome.Feedback.IndexOf("`PublicOrderCurrent`", StringComparison.Ordinal);
            Assert(!unknownOutcome.Succeeded &&
                   unknownOutcome.ErrorCode == EmpirePreviewChecks.UnknownPropertyNameStatus &&
                   unknownOutcome.Feedback.Contains("Best display-title match: `PublicOrderTarget` (game UI title: `Stability`).", StringComparison.Ordinal) &&
                   unknownOutcome.Feedback.Contains("ERROR [UnknownPropertyName]:", StringComparison.Ordinal) &&
                   idxTarget > 0 && idxCurrent > idxTarget,
                $"Best display-title match pointer mismatch:\n{unknownOutcome.Feedback}");

            // Succeeded PropertyBreakdown carrying TopMatchedDisplayTitle must fail SafeResponse.
            var badTitleSucceeded = new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest
                {
                    Viewer = seat, GameId = gameId, LoadId = loadId, Turn = turn,
                    Kind = EmpirePreviewChecks.PropertyBreakdownKind,
                    EntityGuid = ownCity, PropertyName = "PublicOrderTarget"
                },
                SandboxFrame = frame + 1, Succeeded = true, RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = ownCity, PropertyName = "PublicOrderTarget",
                    TopMatchedDisplayTitle = "Leak"
                }
            };
            Assert(!EmpirePreviewChecks.SafeResponse(before, after, badTitleSucceeded.Selection, badTitleSucceeded),
                "Succeeded PropertyBreakdown carrying TopMatchedDisplayTitle must fail SafeResponse.");
        });

        Run("DeepR3D-5: Overbuild models, PlayerViewBoundary seat-safe placement guard, MapDynamicInputs formatting, Bridge source contracts (ZERO FimsRendererEvaluator/LocalEmpire), and ALL line caps", () =>
        {
            var freshOpt = new DistrictPlacementOptionDto();
            Assert(freshOpt.OverbuiltDistrictDefinitionName == null &&
                   freshOpt.OverbuiltDistrictLostFims == null &&
                   freshOpt.OverbuiltDistrictLostPublicOrderNetExact == null &&
                   freshOpt.OverbuiltDistrictLostPollutionNetExact == null &&
                   freshOpt.OverbuiltDistrictLostFortificationBonusExact == null &&
                   freshOpt.OverbuiltDistrictLostStealthDetectionExact == null,
                "All DistrictPlacementOptionDto overbuild properties must default strictly to null.");

            // PlayerViewBoundary.SafePlacementComponents permits seat-safe Synergy/Exploitation/Overbuild/HasExactEngineBreakdown
            // while strictly rejecting desktop-only FimsRendererEvaluator totals and unexplored exploitation tiles.
            var hexMain = new HexTileCompleteState { TileIndex = 77, Column = 1, Row = 1, TerritoryIndex = 3, VisibilityState = "LiveVisible", BaseFims = new FimsDto { Food = 1 } };
            var hexExp = new HexTileCompleteState { TileIndex = 78, Column = 2, Row = 1, TerritoryIndex = 3, VisibilityState = "ExploredFogged", BaseFims = new FimsDto { Industry = 2 } };
            var explored = new Dictionary<int, HexTileCompleteState> { [77] = hexMain, [78] = hexExp };
            var safeOpt = new DistrictPlacementOptionDto
            {
                TileIndex = 77, Column = 1, Row = 1, TerritoryIndex = 3,
                RawTileFims = new FimsDto { Food = 1 },
                BreakdownRequestStatus = "Completed",
                BreakdownDistrictGain = new FimsDto { Industry = 3, Stability = -10 },
                SynergyOnDistrictGain = new FimsDto { Industry = 2 },
                SynergyOnNeighbourGain = new FimsDto { Food = 1 },
                ExploitationTiles = new List<PlacementExploitationDto>
                {
                    new() { TileIndex = 78, HasExploitationDistrict = false, TerrainGains = new FimsDto { Industry = 2 } }
                },
                ExploitationGain = new FimsDto { Industry = 2 },
                OverbuiltDistrictDefinitionName = "Extension_Base_Food",
                OverbuiltDistrictLostFims = new FimsDto { Food = 6, Stability = -10, Pollution = 0 },
                OverbuiltDistrictLostPublicOrderNetExact = -10m,
                OverbuiltDistrictLostPollutionNetExact = 0m,
                OverbuiltDistrictLostFortificationBonusExact = 0m,
                HasExactEngineBreakdown = true
            };
            Assert(PlayerViewBoundary.SafePlacementComponents(safeOpt, hexMain, explored),
                "Seat-safe placement option with Synergy, explored ExploitationTiles, Overbuild loss, and HasExactEngineBreakdown must pass SafePlacementComponents.");

            string tooltip = LiveMapDatabase.FormatPlacementBreakdown(safeOpt, 1, 1);
            Assert(tooltip.Contains("DistrictGain=[I:+3, Stab:-10]", StringComparison.Ordinal) &&
                   tooltip.Contains("DistrictSynergy=[I:+2]", StringComparison.Ordinal) &&
                   tooltip.Contains("NeighbourSynergy=[F:+1]", StringComparison.Ordinal) &&
                   tooltip.Contains("Exploitation=[I:+2]", StringComparison.Ordinal) &&
                   tooltip.Contains("Overbuilds=`Extension_Base_Food`", StringComparison.Ordinal) &&
                   tooltip.Contains("LostStability=-10", StringComparison.Ordinal) &&
                   tooltip.Contains("LostPollution=0", StringComparison.Ordinal),
                $"FormatPlacementBreakdown seat-safe output mismatch:\n{tooltip}");

            // Unexplored exploitation tile rejected.
            safeOpt.ExploitationTiles.Add(new PlacementExploitationDto { TileIndex = 999 });
            Assert(!PlayerViewBoundary.SafePlacementComponents(safeOpt, hexMain, explored),
                "ExploitationTiles containing an unexplored tile must fail SafePlacementComponents.");
            safeOpt.ExploitationTiles.RemoveAt(1);

            // Desktop-only OverallFims / FimsTier / RelocationLoss remain strictly rejected.
            safeOpt.OverallFims = new FimsDto { Industry = 5 };
            Assert(!PlayerViewBoundary.SafePlacementComponents(safeOpt, hexMain, explored), "OverallFims must stay rejected.");
            safeOpt.OverallFims = null;
            safeOpt.FimsTier = 1;
            Assert(!PlayerViewBoundary.SafePlacementComponents(safeOpt, hexMain, explored), "FimsTier must stay rejected.");
            safeOpt.FimsTier = null;
            safeOpt.RelocationLoss = new FimsDto { Food = 0 };
            Assert(!PlayerViewBoundary.SafePlacementComponents(safeOpt, hexMain, explored), "RelocationLoss must stay rejected.");
            safeOpt.RelocationLoss = null;

            // Source contracts: IL-verified bindings + ZERO FimsRendererEvaluator / LocalEmpire / EffectMapper.
            string placementBrk = V065Code("src/HumankindLLMBridge/Orders/PlacementBreakdown.cs");
            string placementDet = V065Code("src/HumankindLLMBridge/Extractors/DistrictPlacementDetails.cs");
            string distPreviews = V065Code("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Districts.cs");
            string mainPreviews = V065Code("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.cs");

            Assert(placementBrk.Contains("MapFimsPublic(request.DistrictGain)", StringComparison.Ordinal) &&
                   placementBrk.Contains("MapFimsPublic(request.SynergieOnDistrictGain)", StringComparison.Ordinal) &&
                   placementBrk.Contains("MapFimsPublic(request.SynergieOnNeighbourGain)", StringComparison.Ordinal) &&
                   placementBrk.Contains("RequestDistrictPropertiesEvaluation", StringComparison.Ordinal) &&
                   placementBrk.Contains("HasExactEngineBreakdown =", StringComparison.Ordinal) &&
                   !placementBrk.Contains("request.ExploitationGain", StringComparison.Ordinal) &&
                   !placementBrk.Contains("request.OutpostRelocationLoss", StringComparison.Ordinal),
                "PlacementBreakdown.cs must forward seat-safe DistrictGain + Synergie gains + RequestDistrictPropertiesEvaluation without raw ExploitationGain/OutpostRelocationLoss.");

            Assert(placementDet.Contains("FillExploitationTileIndicesFor", StringComparison.Ordinal) &&
                   placementDet.Contains("GetDistrictAt", StringComparison.Ordinal) &&
                   placementDet.Contains("MapSafeTileFimsPublic", StringComparison.Ordinal) &&
                   placementDet.Contains("OverbuiltDistrictDefinitionName", StringComparison.Ordinal) &&
                   placementDet.Contains("OverbuiltDistrictLostPublicOrderNetExact", StringComparison.Ordinal) &&
                   placementDet.Contains("OverbuiltDistrictLostPollutionNetExact", StringComparison.Ordinal),
                "DistrictPlacementDetails.cs must wire seat-safe FillExploitationTileIndicesFor, MapSafeTileFimsPublic, and GetDistrictAt overbuild loss.");

            Assert(distPreviews.Contains("using Math = System.Math;", StringComparison.Ordinal) &&
                   distPreviews.Contains("RequestDistrictPropertiesEvaluation", StringComparison.Ordinal) &&
                   distPreviews.Contains("DistrictPropertiesEvaluation", StringComparison.Ordinal) &&
                   distPreviews.Contains("LiveOwnsDistrict", StringComparison.Ordinal) &&
                   distPreviews.Contains("PublicOrderNet", StringComparison.Ordinal) &&
                   distPreviews.Contains("PollutionNet", StringComparison.Ordinal) &&
                   distPreviews.Contains("FortificationBonus", StringComparison.Ordinal) &&
                   distPreviews.Contains("FortificationHealthRatio", StringComparison.Ordinal) &&
                   mainPreviews.Contains("EmpirePreviewChecks.DistrictPropertiesKind", StringComparison.Ordinal),
                "EmpireAndSocietyPreviews.Districts.cs and EmpireAndSocietyPreviews.cs must wire own-district RequestDistrictPropertiesEvaluation + live District properties.");

            foreach (string src in new[] { placementBrk, placementDet, distPreviews })
            {
                Assert(!src.Contains("FimsRendererEvaluator", StringComparison.Ordinal) &&
                       !src.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                       !src.Contains("EffectMapper", StringComparison.Ordinal),
                    "Bridge district placement/properties files must contain ZERO FimsRendererEvaluator, LocalEmpire, or EffectMapper references.");
            }

            // Line caps across ALL edited/created files.
            (string Path, int Cap)[] caps =
            {
                ("src/HumankindArena.Orchestrator/Tools/DefinitionInspectFormatter.cs", 980),
                ("src/HumankindLLMBridge/DefinitionInspector.Extended.cs", 980),
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs", 650),
                ("src/HumankindArena.Contracts/NativeEmpirePreviewModels.Extended.cs", 900),
                ("src/HumankindArena.Contracts/DistrictPlacementOverbuildModels.cs", 980),
                ("src/PlayerScope/BridgeGuard/EmpirePreviewChecks.Extended.cs", 900),
                ("src/HumankindLLMBridge/Orders/PlacementBreakdown.cs", 980),
                ("src/HumankindLLMBridge/Extractors/DistrictPlacementDetails.cs", 980),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.cs", 980),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs", 900),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Districts.cs", 980),
                ("src/HumankindArena.CliHost/Panels/NativeEmpirePreviewPanels.Extended.cs", 900),
                ("src/HumankindArena.Orchestrator/Tools/LiveEmpirePreviewPanel.cs", 900),
                ("src/HumankindArena.Orchestrator/PlayerViewBoundary.cs", 980),
                ("src/HumankindArena.CliHost/Map/MapDynamicInputs.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound03DDistrictOverbuildAndPolishTests.cs", 980)
            };
            foreach (var (rel, cap) in caps)
            {
                Assert(V065FileExists(rel), $"Missing Round 3D file: {rel}");
                int count = V065LineCount(rel);
                Assert(count > 0 && count <= cap, $"{rel} has {count} lines (cap {cap}).");
            }
        });
    }
}
