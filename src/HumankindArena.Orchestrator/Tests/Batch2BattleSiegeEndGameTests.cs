using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Batch 2 (P0-B) regression suite part 1 (Tests #141-#143):
/// battle_preview tool/DTO/handler/failure-mapping, full-field sieges with participant vs third-party
/// Fog-of-War separation, and end-game rule-switch / no-early-ranking semantics. All deterministic,
/// engine-free and offline (the Bridge plugin is never loaded; source scans are comment-aware).
/// </summary>
public static partial class ArchitectureUnitTests
{
    private static void RunBatch2BattleSiegeEndGameTests(Action<string, Action> Run)
    {
        Run("141. Batch2 Battle Preview: Zone-A Schema/4-Empire Byte Parity, Fail-Closed DTO, Adjacency/FoW/Timeout Error Mapping, Request Mutual Exclusion & Parallel-Safe Registration", () =>
        {
            // (a) The tool is Zone A fixed, static schema, read-only, and the 12 Fixed set stays intact
            //     (Batch 3 added the 12th Zone A tool `inspect_definition`; the 11 Batch 2 tools remain).
            var spec = TurnToolCatalog.AllSpecs["battle_preview"];
            Assert(spec.IsFixedPanelTool, "battle_preview must be a Zone A fixed tool.");
            Assert(spec.Cardinality == ToolCardinalityKind.ReadOnlyInspection,
                $"battle_preview cardinality must be ReadOnlyInspection (got {spec.Cardinality}).");
            Assert(spec.MaxCallsPerTurn == 12, $"battle_preview max calls/turn must be 12 (got {spec.MaxCallsPerTurn}).");
            Assert(spec.ShortDescription.Contains("read-only", StringComparison.OrdinalIgnoreCase),
                "battle_preview description must state read-only (no order is ever dispatched).");
            string[] expectedParameters = { "armyId", "targetArmyId", "targetCityId", "targetX", "targetY", "targetTileIndex" };
            foreach (string parameter in expectedParameters)
                Assert(spec.ParameterNames.Contains(parameter), $"battle_preview schema must expose `{parameter}`.");

            var parametersElement = JsonSerializer.SerializeToElement(spec.OpenAiDefinition)
                .GetProperty("function").GetProperty("parameters");
            var requiredElement = parametersElement.GetProperty("required");
            Assert(requiredElement.GetArrayLength() == 1 && requiredElement[0].GetString() == "armyId",
                "battle_preview `required` must contain exactly `armyId` (target selector resolves at runtime, no fabricated enum).");
            foreach (string parameter in expectedParameters)
                Assert(parametersElement.GetProperty("properties").TryGetProperty(parameter, out _),
                    $"battle_preview serialized schema must declare `{parameter}`.");

            var fixedSpecs = TurnToolCatalog.AllSpecs.Values.Where(s => s.IsFixedPanelTool).Select(s => s.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
            Assert(fixedSpecs.Count == 12, $"Zone A must stay exactly 12 fixed tools (found {fixedSpecs.Count}: {string.Join(",", fixedSpecs)}).");
            foreach (string fixedTool in new[]
                     {
                         "view_panel", "read_manual", "map_atlas", "map_city", "map_hex", "map_pins", "map_route",
                         "battle_preview", "inspect_definition", "save_notes", "send_feedback", "end_turn"
                     })
                Assert(fixedSpecs.Contains(fixedTool), $"Zone A fixed tool set must contain `{fixedTool}`.");
            Batch2AssertContains(TurnToolCatalog.FormatLiveCatalogMarkdownSummary(), "| Zone A (Fixed) | `battle_preview` |",
                "The live catalog markdown summary must list battle_preview in Zone A.");

            // (b) Four-empire byte-identical schema: every empire receives EXACTLY the same serialized definition.
            string? baselineJson = null;
            string? baselineInspectJson = null;
            string? baselineFixedSet = null;
            for (int empire = 0; empire < 4; empire++)
            {
                var perEmpireView = Batch2BaseView(empire);
                var palette = TurnToolCatalog.EvaluateDynamicPalette(perEmpireView, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                Assert(palette.ActiveToolNames.Contains("battle_preview"),
                    $"E{empire}: battle_preview must be mounted in every fixed palette (never pruned).");
                string toolJson = palette.OpenAiTools.Select(Batch2Serialize)
                    .First(json => json.Contains("\"name\":\"battle_preview\"", StringComparison.Ordinal));
                baselineJson ??= toolJson;
                Assert(toolJson == baselineJson, $"E{empire}: battle_preview schema must be byte-identical across the four empires.");
                // Batch 3: the 12th Zone A tool must also stay a static, byte-identical schema for all four empires.
                var inspectSpec = TurnToolCatalog.AllSpecs["inspect_definition"];
                Assert(inspectSpec.IsFixedPanelTool &&
                       inspectSpec.Cardinality == ToolCardinalityKind.ReadOnlyInspection &&
                       inspectSpec.MaxCallsPerTurn == 12,
                    "inspect_definition must be a Zone A read-only fixed tool with maxCalls=12.");
                string inspectJson = palette.OpenAiTools.Select(Batch2Serialize)
                    .First(json => json.Contains("\"name\":\"inspect_definition\"", StringComparison.Ordinal));
                baselineInspectJson ??= inspectJson;
                Assert(inspectJson == baselineInspectJson,
                    $"E{empire}: inspect_definition schema must be byte-identical across the four empires (no per-empire enum/default drift).");
                string fixedSet = string.Join("|", palette.ActiveToolNames
                    .Where(n => TurnToolCatalog.AllSpecs.TryGetValue(n, out var s) && s.IsFixedPanelTool)
                    .OrderBy(n => n, StringComparer.Ordinal));
                baselineFixedSet ??= fixedSet;
                Assert(fixedSet == baselineFixedSet, $"E{empire}: the Zone A fixed tool set must be identical for all four empires.");
            }

            // (c) Fail-closed DTO defaults: no strengths/units/forecast until the engine proves a valid battle.
            var preview = new BattlePreviewDto();
            Assert(!preview.Succeeded && !preview.IsValid && preview.UnavailableReason.Length == 0 && preview.Message.Length == 0,
                "BattlePreviewDto must default Succeeded=false, IsValid=false, empty reason/message.");
            Assert(preview.Attacker == null && preview.Defender == null && preview.InstantForecast == null,
                "BattlePreviewDto must expose NO attacker/defender group and NO instant forecast until valid.");
            Assert(!preview.IncludeInstantForecast && preview.ViewerEmpireIndex == -1 && preview.AttackerEmpireIndex == -1 && preview.DefenderEmpireIndex == -1,
                "BattlePreviewDto viewer/empire indices must default to -1 and instant forecast must default off.");
            Assert(preview.BattleTileIndex == -1 && preview.AttackerTileIndex == -1 && preview.BattleColumn == -1 && preview.BattleRow == -1 &&
                   preview.AttackerIsAdjacent==null && preview.EngineValid==null && preview.IsFinished==null && preview.DefenderKind.Length == 0,
                "BattlePreviewDto battle theatre coordinates must default to -1 / adjacency unknown / defender kind empty.");
            Assert(preview.Reinforcements.Count == 0 && preview.CapturePoints.Count == 0 && preview.BattleAreaTileIndices.Count == 0 &&
                   preview.Modifiers.Count == 0 && preview.Warnings.Count == 0,
                "BattlePreviewDto viewer-visible lists must default empty (no fabricated rows).");

            var group = new BattleGroupPreviewDto();
            Assert(group.Role.Length == 0 && group.EmpireIndex == -1 && group.MainCombatStrength == null &&
                   group.ReinforcementCombatStrength == null && group.MainArmyInfoIndex == null && group.UnitCount == null,
                "Undisclosed group values are unknown and distinct from zero.");
            Assert(group.Units.Count == 0 && group.ReinforcementArmies.Count == 0 && group.PotentialThirdPartyArmies.Count == 0 &&
                   group.ReinforcementArmyInfoIndexes.Count == 0 && group.PotentialThirdPartyArmyInfoIndexes.Count == 0,
                "BattleGroupPreviewDto participant lists must default empty.");

            var unit = new BattlePreviewUnitDto();
            Assert(unit.GroupRole.Length == 0 && unit.EmpireIndex == -1 && unit.TileIndex == -1 && unit.Column == -1 && unit.Row == -1 &&
                   unit.HealthMax == null && unit.HealthRatio == null && unit.CombatStrength == null && unit.UnitGuid==null && !unit.IsVisibleToViewer &&
                   unit.UnitDefinitionName.Length == 0,
                "BattlePreviewUnitDto must default unknown unit scalars to null and never assume visibility.");
            var capturePoint = new BattleCapturePointDto();
            Assert(capturePoint.TileIndex == -1 && capturePoint.Column == -1 && capturePoint.Row == -1 &&
                   capturePoint.OwnerEmpireIndex == -1 && capturePoint.OriginatorEmpireIndex == null && capturePoint.OriginatorGuid==null &&
                   capturePoint.OwnerGroup.Length == 0 && !capturePoint.IsVisibleToViewer,
                "BattleCapturePointDto must default coordinates/owners to -1 and visibility false.");
            var modifier = new BattlePreviewModifierDto();
            Assert(modifier.Label.Length == 0 && modifier.GroupRole.Length == 0 && modifier.Source.Length == 0 && modifier.Value == null,
                "A missing modifier is null. Real negative values remain signed.");
            var forecast = new BattleInstantForecastDto();
            Assert(!forecast.Available && forecast.Winner.Length == 0 && forecast.TotalFortificationDamage == null &&
                   forecast.AttackerUnits.Count == 0 && forecast.DefenderUnits.Count == 0,
                "BattleInstantForecastDto must default unavailable with no fabricated losses.");
            var request = new BattlePreviewRequestDto();
            Assert(request.ArmyGuid == 0UL && request.TargetArmyGuid == 0UL && request.TargetDistrictGuid == 0UL &&
                   request.TargetTileIndex == -1 && request.TargetGuid == 0UL && !request.IncludeInstantForecast,
                "BattlePreviewRequestDto must default an unset target to sentinel values and AI instant forecast OFF.");

            // (d) Request mutual exclusion: exactly ONE target selector, aliases are never guessed.
            var selectorView = Batch2BaseView(0);
            selectorView.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 9001UL,
                OwnerEmpireIndex = 1,
                Column = 25,
                Row = 15,
                TileIndex = 15 * 76 + 25,
                CombatStrength = 80f
            });
            Dictionary<string, string> Args(params (string Key, string Value)[] pairs)
            {
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var pair in pairs) map[pair.Key] = pair.Value;
                return map;
            }

            var ambiguous = InspectionAndMetaToolHandler.BuildBattlePreviewRequest(
                Args(("targetArmyId", "9001"), ("targetCityId", "791")), selectorView, 501UL);
            Assert(ambiguous.Request == null && ambiguous.ErrorCode == "AmbiguousTarget" &&
                   ambiguous.Error!.Contains("exactly ONE target selector", StringComparison.Ordinal),
                "Two target selectors must be rejected with AmbiguousTarget (no precedence guessing).");

            var missing = InspectionAndMetaToolHandler.BuildBattlePreviewRequest(Args(), selectorView, 501UL);
            Assert(missing.Request == null && missing.ErrorCode == "MissingTarget" &&
                   missing.Error!.Contains("Visible foreign armies:", StringComparison.Ordinal) &&
                   missing.Error.Contains("targetArmyId=9001", StringComparison.Ordinal),
                "A missing target selector must fail with MissingTarget and list currently visible foreign armies.");

            var halfCoordinates = InspectionAndMetaToolHandler.BuildBattlePreviewRequest(Args(("targetX", "21")), selectorView, 501UL);
            Assert(halfCoordinates.Request == null && halfCoordinates.ErrorCode == "MissingCoordinates",
                "A single coordinate component must be rejected with MissingCoordinates.");

            var invalidArmyTarget = InspectionAndMetaToolHandler.BuildBattlePreviewRequest(Args(("targetArmyId", "abc")), selectorView, 501UL);
            Assert(invalidArmyTarget.Request == null && invalidArmyTarget.ErrorCode == "InvalidTarget",
                "A non-numeric targetArmyId must be rejected with InvalidTarget.");
            var zeroArmyTarget = InspectionAndMetaToolHandler.BuildBattlePreviewRequest(Args(("targetArmyId", "0")), selectorView, 501UL);
            Assert(zeroArmyTarget.Request == null && zeroArmyTarget.ErrorCode == "InvalidTarget",
                "GUID 0 is the unresolved sentinel and must be rejected as InvalidTarget.");

            var outOfBounds = InspectionAndMetaToolHandler.BuildBattlePreviewRequest(Args(("targetTileIndex", "9999")), selectorView, 501UL);
            Assert(outOfBounds.Request == null && outOfBounds.ErrorCode == "OutOfBounds",
                "An out-of-map targetTileIndex must be rejected with OutOfBounds.");

            var byArmy = InspectionAndMetaToolHandler.BuildBattlePreviewRequest(Args(("targetArmyId", "9001")), selectorView, 501UL);
            Assert(byArmy.Request != null && byArmy.Request.TargetArmyGuid == 9001UL && byArmy.Request.ArmyGuid == 501UL &&
                   byArmy.Request.TargetTileIndex == -1 && byArmy.Request.TargetGuid == 0UL,
                "targetArmyId must map to BattlePreviewRequestDto.TargetArmyGuid only.");
            var byCity = InspectionAndMetaToolHandler.BuildBattlePreviewRequest(Args(("targetCityId", "791")), selectorView, 501UL);
            Assert(byCity.Request != null && byCity.Request.TargetSettlementGuid == 791UL && byCity.Request.TargetGuid==0,
                "targetCityId must select a specific visible settlement center.");
            var byCoords = InspectionAndMetaToolHandler.BuildBattlePreviewRequest(Args(("targetX", "21"), ("targetY", "15")), selectorView, 501UL);
            Assert(byCoords.Request != null && byCoords.Request.TargetTileIndex == 15 * 76 + 21,
                "targetX/targetY must map to the engine tile index y*Width+x.");

            // (e) Failure mapping: unavailable / timeout / non-adjacent / fogged must be explicit ERROR tags.
            (string Reason, string ExpectedCode, string ExpectedText)[] failureCases =
            {
                ("TimedOut", "BattlePreviewTimedOut", "ERROR [BattlePreviewTimedOut]"),
                ("NeedAdjacentFirst", "BattlePreviewNotAdjacent", "ERROR [BattlePreviewNotAdjacent]"),
                ("UnderFog", "BattlePreviewNotVisible", "ERROR [BattlePreviewNotVisible]"),
                ("NotVisible", "BattlePreviewNotVisible", "ERROR [BattlePreviewNotVisible]"),
                ("NotOwnArmy", "BattlePreviewUnavailable", "ERROR [BattlePreviewUnavailable]"),
                ("SandboxUnavailable", "BattlePreviewUnavailable", "ERROR [BattlePreviewUnavailable]"),
                ("SomethingElse", "BattlePreviewUnavailable", "ERROR [BattlePreviewUnavailable]")
            };
            foreach (var failureCase in failureCases)
            {
                var failed = new BattlePreviewDto
                {
                    Succeeded = false,
                    IsValid = false,
                    UnavailableReason = failureCase.Reason,
                    Message = "engine did not return a preview"
                };
                var (errorCode, text) = InspectionAndMetaToolHandler.FormatBattlePreviewFailure(failed);
                Assert(errorCode == failureCase.ExpectedCode,
                    $"UnavailableReason={failureCase.Reason} must map to {failureCase.ExpectedCode} (got {errorCode}).");
                Batch2AssertContains(text, failureCase.ExpectedText, $"UnavailableReason={failureCase.Reason} headline");
                Batch2AssertContains(text, "READ-ONLY: NO order was dispatched",
                    $"UnavailableReason={failureCase.Reason} must state that no order was dispatched.");
                Batch2AssertContains(text, $"UnavailableReason=`{failureCase.Reason}`",
                    $"UnavailableReason={failureCase.Reason} must be echoed machine-readably.");
                Batch2AssertNotContains(text, "SUCCESS", $"UnavailableReason={failureCase.Reason} must never be reported as success.");
            }
            Batch2AssertContains(InspectionAndMetaToolHandler.FormatBattlePreviewFailure(
                    new BattlePreviewDto { Succeeded = false, UnavailableReason = "NeedAdjacentFirst" }).Text,
                "ADJACENT", "The non-adjacent failure must tell the caller battle_preview v1 requires adjacency.");

            // (f) Valid preview rendering: both sides' strengths/units and an explicit "instant forecast withheld".
            var ownArmy = selectorView.Military.OwnArmies[0];
            ownArmy.Column = 21;
            ownArmy.Row = 15;
            ownArmy.TileIndex = 15 * 76 + 21;
            var validPreview = new BattlePreviewDto
            {
                Succeeded = true,
                IsValid = true,
                ViewerEmpireIndex = 0,
                AttackerArmyGuid = 501UL,
                AttackerEmpireIndex = 0,
                DefenderGuid = 9001UL,
                DefenderEmpireIndex = 1,
                DefenderKind = "Army",
                BattleTileIndex = 15 * 76 + 21,
                BattleColumn = 15,
                BattleRow = 15,
                AttackerIsAdjacent = true,
                Attacker = new BattleGroupPreviewDto
                {
                    Role = "Attacker",
                    EmpireIndex = 0,
                    MainCombatStrength = 120f,
                    ReinforcementCombatStrength = 0f,
                    UnitCount = 1
                },
                Defender = new BattleGroupPreviewDto
                {
                    Role = "Defender",
                    EmpireIndex = 1,
                    MainCombatStrength = 80f,
                    ReinforcementCombatStrength = 10f,
                    UnitCount = 2
                }
            };
            validPreview.Attacker.Units.Add(new BattlePreviewUnitDto
            {
                GroupRole = "Attacker",
                EmpireIndex = 0,
                UnitGuid = 601UL,
                UnitDefinitionName = "Unit_Era1_Scout",
                TileIndex = 15 * 76 + 21,
                Column = 21,
                Row = 15,
                HealthMax = 100f,
                HealthRatio = 1f,
                CombatStrength = 20f,
                IsVisibleToViewer = true
            });
            string Preview() => InspectionAndMetaToolHandler.FormatBattlePreviewResult(selectorView, ownArmy, validPreview, 501UL);
            // A valid matchup alone cannot authorize an attack. Exercise the original unverified case first.
            string unverified = Preview();
            Assert(unverified.Contains("UNVERIFIED") && !unverified.Contains("`armyId=501`") && !unverified.Contains("`targetId=9001`"),
                "An unverified matchup must not suggest attack arguments.");
            validPreview.DirectOrderAllowed = false;
            Assert(!Preview().Contains("`targetId=9001`"), "A failed direct check must omit the suggestion.");
            validPreview.DirectOrderAllowed = true;
            validPreview.BattleCreationAllowed = false;
            Assert(!Preview().Contains("`targetId=9001`"), "Uncreatable battles must omit the suggestion.");
            validPreview.BattleCreationAllowed = true;
            var previousApproach = validPreview.ApproachPreviewStatus;
            validPreview.ApproachPreviewStatus = "Confirmed";
            Assert(!Preview().Contains("`targetId=9001`"), "An approach preview cannot stand in for a direct attack.");
            validPreview.ApproachPreviewStatus = previousApproach;
            string rendered = Preview();
            Batch2AssertContains(rendered, "## Battle Preview (READ-ONLY, no order dispatched)", "battle preview title");
            Batch2AssertContains(rendered, "-> Army `9001` @(15,15)", "battle preview target line");
            Batch2AssertContains(rendered, "Engine check: **VALID battle combination**", "battle preview validity statement");
            Batch2AssertContains(rendered, "Attacker [owner=", "battle preview attacker group");
            Batch2AssertContains(rendered, "MainStr=`120`", "battle preview attacker main strength");
            Batch2AssertContains(rendered, "Defender [owner=", "battle preview defender group");
            Batch2AssertContains(rendered, "MainStr=`80`", "battle preview defender main strength");
            Batch2AssertContains(rendered, "VisibleUnits=`1`", "battle preview visible-unit count");
            Batch2AssertContains(rendered, "`Unit_Era1_Scout`", "battle preview unit roster");
            Batch2AssertContains(rendered, "HP=100%", "battle preview unit health");
            Batch2AssertContains(rendered, "No reinforcement armies visible to your seat.", "no fabricated reinforcements");
            Batch2AssertContains(rendered, "VisibleReinforcementStr=`0`", "only visible reinforcement rows contribute to the display");
            Batch2AssertContains(rendered, "Instant-resolve forecast: **NOT exposed**", "AI-only instant forecast withheld");
            Batch2AssertContains(rendered, "This call is read-only: NO order was dispatched", "read-only statement");
            Batch2AssertContains(rendered, "`armyId=501`", "next-step attack hint armyId");
            Batch2AssertContains(rendered, "`targetId=9001`", "next-step attack hint targetId");
            Assert(validPreview.InstantForecast == null, "A rendered successful preview must still carry InstantForecast=null.");

            // (g) Parallel-safe execution + system-prompt / catalog / handler registration consistency.
            Assert(EmpireTurnToolSession.ParallelSafeReadOnlyTools.Contains("battle_preview"),
                "battle_preview is read-only and must be registered in EmpireTurnToolSession.ParallelSafeReadOnlyTools.");
            Assert(new InspectionAndMetaToolHandler().HandledTools.Contains("battle_preview"),
                "InspectionAndMetaToolHandler must own the battle_preview case.");
            string systemPrompt = LlmResponseParser.BuildToolCallingSystemPrompt(0, "Babylonians", 600, 4);
            Batch2AssertContains(systemPrompt, "Zone A — 12 Fixed", "system prompt must keep the 12-tool Zone A header");
            Batch2AssertContains(systemPrompt, "`battle_preview(armyId", "system prompt must document battle_preview usage");
            Batch2AssertContains(systemPrompt, "READ-ONLY pre-attack engine forecast", "system prompt must label battle_preview read-only");

            // (h) Bridge-side fail-closed contract markers (offline source scan; the net472 plugin cannot be loaded here).
            string bridgePreviewPath = Path.Combine(Batch2RepoRoot, "src", "HumankindLLMBridge", "Orders", "BattlePreviewOrders.cs");
            string bridgeHttpPath = Path.Combine(Batch2RepoRoot, "src", "HumankindLLMBridge", "BridgeHttpServer.cs");
            Assert(File.Exists(bridgePreviewPath), $"Expected Bridge battle-preview order file at {bridgePreviewPath}");
            Assert(File.Exists(bridgeHttpPath), $"Expected Bridge HTTP server file at {bridgeHttpPath}");
            string bridgePreviewCode = StripCSharpComments(File.ReadAllText(bridgePreviewPath));
            foreach (string marker in new[] { "RequestBattlePreview", "PlayerRequest.Read(", "EngineValid=native.IsValid", "UnderFog", "NotVisible", "NotOwnArmy", "TimedOut", "SandboxUnavailable", "InstantForecastWithheld" })
                Batch2AssertContains(bridgePreviewCode, marker, $"Bridge BattlePreviewOrders must keep the `{marker}` fail-closed marker.");
            Batch2AssertNotContains(bridgePreviewCode, "InstantForecast = new", "Bridge must never populate the AI-only InstantForecast payload.");
            string bridgeHttpCode = StripCSharpComments(File.ReadAllText(bridgeHttpPath));
            Batch2AssertContains(bridgeHttpCode, "battle-preview", "HTTP route `/api/v1/empires/{index}/battle-preview` must exist.");
            Batch2AssertContains(bridgeHttpCode, "wonder-placement-preview", "HTTP route for read-only wonder placement preview must exist.");
        });

        Run("142. Batch2 Siege: Full-Field DTO Defaults, Viewer-Role Truth Table, Participant vs Third-Party FoW in [L2.1]/[L2.4]/Military Panel", () =>
        {
            // (a) Full viewer-safe SiegeInfo surface, fail-closed defaults.
            var siege = new SiegeSummaryDto();
            Assert(siege.SiegeGuid == 0UL && siege.BattleGuid == 0UL && siege.SettlementGuid == 0UL && siege.BesiegerArmyGuid == 0UL,
                "SiegeSummaryDto GUIDs must default to 0.");
            Assert(siege.SiegeState.Length == 0 && siege.SettlementName.Length == 0 && siege.ViewerRole.Length == 0 &&
                   siege.SiegeEngineFailureFlags.Length == 0 && siege.MilitiaDefinitionName.Length == 0 &&
                   siege.MilitiaLocalizedName.Length == 0 && siege.FortificationImprovementDefinitionName.Length == 0 &&
                   siege.FortificationLocalizedName.Length == 0,
                "SiegeSummaryDto string unknowns must default empty.");
            Assert(siege.TileIndex == -1 && siege.Column == -1 && siege.Row == -1 &&
                   siege.BesiegerEmpireIndex == -1 && siege.DefenderEmpireIndex == -1 && siege.OriginalOwnerEmpireIndex == -1,
                "SiegeSummaryDto indices/coordinates must default to -1 (never fabricated 0).");
            Assert(siege.SettlementFortification == null && siege.SiegeWorksStock == null && siege.SiegeWorksNet == null &&
                   siege.SiegeWorksMax == null && siege.CurrentMilitiaCount == null && siege.MilitiaFatigueStock == null &&
                   siege.MilitiaFatigueNet == null && siege.MilitiaFatigueMax == null &&
                   siege.BesiegersCombatStrength == null && siege.DefendersCombatStrength == null,
                "SiegeSummaryDto numeric strengths/works/fatigue must default to null.");
            Assert(siege.CanLaunchAssault == null && siege.CanLaunchSortie == null && siege.WaitingForBesiegerFirstAction == null &&
                   !siege.IsVisibleToViewer && siege.BesiegingArmyGuids.Count == 0 && siege.DefendingArmyGuids.Count == 0,
                "SiegeSummaryDto action flags must default null and army lists empty (fail closed).");
            Assert(new MilitaryCompleteState().ActiveSieges.Count == 0,
                "MilitaryCompleteState.ActiveSieges must default to an empty list (an unseen siege is never counted).");

            // (b) Viewer-role truth table: participants first, visible third party only when the tile is visible,
            //     an under-fog third party is dropped entirely (empty role = caller must drop the row).
            Assert(BridgeViewerSafetyRules.ResolveSiegeViewerRole(true, false, false) == BattleActionPolicy.ViewerRoleBesieger,
                "Besieger must keep its role even under fog (own battle).");
            Assert(BridgeViewerSafetyRules.ResolveSiegeViewerRole(false, true, false) == BattleActionPolicy.ViewerRoleDefender,
                "Defender must keep its role even under fog (own battle).");
            Assert(BridgeViewerSafetyRules.ResolveSiegeViewerRole(true, true, true) == BattleActionPolicy.ViewerRoleBesieger,
                "Besieger takes precedence over defender in the role resolver.");
            Assert(BridgeViewerSafetyRules.ResolveSiegeViewerRole(false, false, true) == BattleActionPolicy.ViewerRoleThirdPartyVisible,
                "A visible third-party siege must be ThirdPartyVisible (public summary only).");
            Assert(BridgeViewerSafetyRules.ResolveSiegeViewerRole(false, false, false).Length == 0,
                "An under-fog third-party siege must resolve to an empty role so the row (and its count) is dropped.");
            Assert(BridgeViewerSafetyRules.CanExposeSiegeFullFields(BattleActionPolicy.ViewerRoleBesieger) &&
                   BridgeViewerSafetyRules.CanExposeSiegeFullFields(BattleActionPolicy.ViewerRoleDefender),
                "Besieger/Defender are participants and may see full siege fields.");
            Assert(!BridgeViewerSafetyRules.CanExposeSiegeFullFields(BattleActionPolicy.ViewerRoleThirdPartyVisible) &&
                   !BridgeViewerSafetyRules.CanExposeSiegeFullFields(string.Empty) &&
                   !BridgeViewerSafetyRules.CanExposeSiegeFullFields(null!),
                "Third-party / unknown roles must never expose full siege fields.");

            // (c) Military panel: participant sees every engine field + the siege_command routing hint.
            var view = Batch2BaseView(0);
            var participant = Batch2MakeSiege(BattleActionPolicy.ViewerRoleBesieger);
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid=participant.BattleGuid, BattleType="Siege", BattleState="Siege", AttackerEmpireIndex=0, DefenderEmpireIndex=1,
                ViewerTurn=new(){EmpireIndex=0,BattleState="Siege",ViewerRole="Attacker",OwnContenderVerified=true,
                    CanContinueSiegeNow=true,CanAbandonSiegeNow=true}
            });
            string participantLine = EnginePanelInspector.FormatSiegeLine(participant, view);
            foreach (string token in new[]
                     {
                         "**Siege**", "battleId=\"770042\"", "Settlement=`Babylon`", "You=BESIEGER", "State=`Assault`",
                         "Works=`40`", "max `100`", "Militia=`3/10`", "Fatigue=`6`", "Fortification=`55`",
                         "SiegeForceStrength (local siege armies + militia): Besiegers=`120`", "CanLaunchAssault=`True`", "CanLaunchSortie=`True`",
                         "WaitingForBesiegerFirstAction=`True`", "SiegeEngineFailureFlags=`CoastalSiege`",
                         "BesiegingArmies=[501]", "DefendingArmies=[601]", "siege_command(battleId=\"770042\"",
                         "FortificationImprovement=`Walls`"
                     })
                Batch2AssertContains(participantLine, token, "Military panel participant siege line");

            // (d) Third-party visible row keeps ONLY the public summary; every participant-only input is stripped.
            var thirdParty = Batch2MakeSiege(BattleActionPolicy.ViewerRoleThirdPartyVisible);
            string thirdPartyLine = EnginePanelInspector.FormatSiegeLine(thirdParty, view);
            Batch2AssertContains(thirdPartyLine, "ThirdPartyVisible", "third-party siege role label");
            Batch2AssertContains(thirdPartyLine, "participant-only", "third-party siege must state participant-only fields are withheld");
            Batch2AssertContains(thirdPartyLine, "Works=`40`", "third-party siege may still show the public works summary");
            foreach (string hiddenToken in new[]
                     {
                         "CanLaunchAssault", "CanLaunchSortie", "SiegeEngineFailureFlags", "BesiegingArmies", "DefendingArmies",
                         "siege_command(battleId"
                     })
                Batch2AssertNotContains(thirdPartyLine, hiddenToken,
                    $"Third-party siege row must not leak participant-only `{hiddenToken}`.");

            // (e) Active Sieges section: participant rows are ordered first, count/participant counters are honest.
            view.Military.ActiveSieges.Add(thirdParty);
            view.Military.ActiveSieges.Add(participant);
            view.Military.ActiveSieges.Add(null!);
            string section = EnginePanelInspector.FormatActiveSiegesSection(view);
            Batch2AssertContains(section, "### Active Sieges (`siege_command` | visible=2, participant=1)", "Active Sieges header counters");
            Batch2AssertContains(section, "Third-party visible sieges are Fog-of-War public info only", "Active Sieges third-party FoW notice");
            int participantIndex = section.IndexOf("You=BESIEGER", StringComparison.Ordinal);
            int thirdPartyIndex = section.IndexOf("ThirdPartyVisible", StringComparison.Ordinal);
            Assert(participantIndex >= 0 && thirdPartyIndex >= 0 && participantIndex < thirdPartyIndex,
                "Participant sieges must be rendered before third-party-visible sieges.");

            // (f) Cities panel tag: own-settlement siege gets the full actionable fields; third party gets none.
            string participantTag = EnginePanelInspector.FormatSettlementSiegeTag(participant, view, view.Meta.WorldWidth);
            Batch2AssertContains(participantTag, "- **Active Siege (20,15)", "cities panel participant siege tag coordinates");
            Batch2AssertContains(participantTag, "battleId=\"770042\"", "cities panel participant siege battle id");
            Batch2AssertContains(participantTag, "CanAssault=`True`", "cities panel participant siege assault flag");
            string thirdPartyTag = EnginePanelInspector.FormatSettlementSiegeTag(thirdParty, view, view.Meta.WorldWidth);
            Batch2AssertNotContains(thirdPartyTag, "CanAssault", "cities panel third-party siege tag must not expose CanAssault.");
            Batch2AssertNotContains(thirdPartyTag, "CanSortie", "cities panel third-party siege tag must not expose CanSortie.");
            Batch2AssertNotContains(thirdPartyTag, "SiegeEngineFailureFlags", "cities panel third-party siege tag must not expose engine flags.");

            // (g) [L2.1] prompt: participant telemetry is actionable; third-party telemetry is FoW-public only.
            var participantPromptView = Batch2BaseView(0);
            participantPromptView.Military.ActiveSieges.Add(participant);
            string participantPrompt = Batch2Prompt(participantPromptView);
            string participantPromptLine = Batch2LineContaining(participantPrompt, "- **Active Siege Telemetry (`siege_command`)**");
            Assert(participantPromptLine.Length > 0, "[L2.1] must render Active Siege Telemetry for a participant siege.");
            foreach (string token in new[] { "role=`Besieger`", "state=`Assault`", "BattleId=`770042`", "CanAssault=`True`", "SiegeWorks=`40/100`" })
                Batch2AssertContains(participantPromptLine, token, "[L2.1] participant siege telemetry");

            var thirdPartyPromptView = Batch2BaseView(0);
            thirdPartyPromptView.Military.ActiveSieges.Add(thirdParty);
            string thirdPartyPrompt = Batch2Prompt(thirdPartyPromptView);
            string thirdPartyPromptLine = Batch2LineContaining(thirdPartyPrompt, "- **Active Siege Telemetry (`siege_command`)**");
            Assert(thirdPartyPromptLine.Length > 0, "[L2.1] must still report a third-party-visible siege as public telemetry.");
            Batch2AssertContains(thirdPartyPromptLine, "third-party public view", "[L2.1] third-party siege must be labeled public-only");
            Batch2AssertNotContains(thirdPartyPromptLine, "CanAssault", "[L2.1] third-party siege must not include CanAssault.");
            Batch2AssertNotContains(thirdPartyPromptLine, "SiegeEngineFailureFlags", "[L2.1] third-party siege must not include engine failure flags.");

            // (h) [L2.4] per-settlement ACTIVE SIEGE line honours the same separation.
            var settlementPromptView = Batch2BaseView(0);
            settlementPromptView.Settlements[0].ActiveSiege = participant;
            string settlementPrompt = Batch2Prompt(settlementPromptView);
            string siegePromptLine = Batch2LineContaining(settlementPrompt, "- **[ACTIVE SIEGE]**");
            Assert(siegePromptLine.Length > 0, "[L2.4] must render the settlement ACTIVE SIEGE line.");
            Batch2AssertContains(siegePromptLine, "role=`Besieger`", "[L2.4] participant siege role");
            Batch2AssertContains(siegePromptLine, "CanAssault=`True`", "[L2.4] participant siege action availability");

            var settlementThirdPartyView = Batch2BaseView(0);
            settlementThirdPartyView.Settlements[0].ActiveSiege = thirdParty;
            string settlementThirdPartyPrompt = Batch2Prompt(settlementThirdPartyView);
            string settlementThirdPartyLine = Batch2LineContaining(settlementThirdPartyPrompt, "- **[ACTIVE SIEGE]**");
            Assert(settlementThirdPartyLine.Length > 0, "[L2.4] must still render the third-party-visible ACTIVE SIEGE line.");
            Batch2AssertNotContains(settlementThirdPartyLine, "CanAssault", "[L2.4] third-party siege line must not expose participant actions.");
            Batch2AssertNotContains(settlementThirdPartyLine, "SiegeEngineFailureFlags", "[L2.4] third-party siege line must not expose engine flags.");
        });

        Run("143. Batch2 EndGame: Activation-Switch Semantics (Not Progress), IsMetKnown Fail-Closed, NotEnded Ranking Withhold & EndGame-Only Final Fame", () =>
        {
            // (a) DTO semantics: IsEnabled is a RULE SWITCH, IsMetKnown stays false (no forbidden trigger APIs).
            var status = new EndGameStatusDto();
            Assert(status.DefinitionName.Length == 0 && status.ActiveDefinitionName.Length == 0 && status.EndGameStatus.Length == 0 &&
                   status.TriggeredConditionType.Length == 0 && status.IsEndless == null && status.TurnLimit == null &&
                   status.IsInPostEndGame == null && status.BlockContinueGame == null && !status.FinalRankingsAvailable,
                "EndGameStatusDto must leave unavailable settings null.");
            Assert(status.Conditions.Count == 0 && status.RankedEmpires.Count == 0 && status.FinalRankedEmpireIndexes.Count == 0 &&
                   status.LastHumanStanding == null,
                "EndGameStatusDto must default empty rule/ranking lists and null LHS progress.");
            var condition = new EndGameConditionDto();
            Assert(condition.IsEnabled == null && !condition.IsMetKnown && condition.IsMet == null && condition.IsTriggered == null && !condition.IsHidden &&
                   condition.TurnLimit == null && condition.ValueThreshold == null && condition.EraLimit == null &&
                   condition.NumberOfConcurentTurnBeforeEnd == null && condition.ProgressText == null && condition.ParameterNotes.Count == 0,
                "EndGameConditionDto must default IsMetKnown=false and every unknown measurement null (never a predicted 'met').");
            var lhs = new LastHumanStandingProgressDto();
            Assert(lhs.SovereignMajorEmpireCount == null && lhs.TotalMajorEmpireCount == null && lhs.GlobalPollutionStock == null &&
                   lhs.GlobalPollutionThreshold == null && lhs.OnlyOneSovereignRemains == null && lhs.PollutionTriggerEnabled == null &&
                   lhs.GlobalPollutionReached == null && lhs.EliminatedEmpireIndices.Count == 0 && lhs.VassalizedEmpireIndices.Count == 0,
                "LastHumanStandingProgressDto must leave unknown counts, pollution and their derived flags null.");
            var ranked = new EndGameRankedEmpireDto();
            Assert(ranked.EmpireIndex == -1 && ranked.Rank == -1 && ranked.FinalFame == null && ranked.EmpireName.Length == 0 &&
                   ranked.IsAlive == null && !ranked.IsSelf,
                "EndGameRankedEmpireDto must preserve absent rank/index and unknown final Fame and survival.");
            Assert(new EmpireCompleteHumanView().Meta.EndGame != null,
                "TurnMetaAndVictoryState.EndGame must always be a non-null DTO instance.");

            // (b) Final rankings are exposed ONLY for the exact EndGame status.
            Assert(BridgeViewerSafetyRules.CanExposeFinalRankings("EndGame"), "Status EndGame must allow engine-authoritative final rankings.");
            Assert(BridgeViewerSafetyRules.CanExposeFinalRankings("endgame"),
                "Status matching must be case-insensitive for engine enum spelling variants.");
            foreach (string withheldStatus in new[] { "NotEnded", "LastTurn", "Finished", "", "Unknown" })
                Assert(!BridgeViewerSafetyRules.CanExposeFinalRankings(withheldStatus),
                    $"Status `{withheldStatus}` must never expose final rankings (no early outcome leak).");
            Assert(!BridgeViewerSafetyRules.CanExposeFinalRankings(null!),
                "A missing end-game status must fail closed and withhold final rankings.");
            Assert(BridgeViewerSafetyRules.IsEndGameConditionEnabled(true) && !BridgeViewerSafetyRules.IsEndGameConditionEnabled(false),
                "The activation-switch helper must pass the engine rule switch through unchanged (it is not progress).");

            EndGameStatusDto BuildNotEndedStatus()
            {
                var end = new EndGameStatusDto
                {
                    DefinitionName = "EndGameDefinition_TurnLimit",
                    ActiveDefinitionName = "EndGameDefinition_TurnLimit",
                    EndGameStatus = "NotEnded",
                    TurnLimit = 300,
                    Conditions =
                    {
                        new EndGameConditionDto
                        {
                            DefinitionName = "EndGameCondition_TurnLimit",
                            TypeName = "TurnLimit",
                            IsEnabled = true,
                            TurnLimit = 300
                        },
                        new EndGameConditionDto
                        {
                            DefinitionName = "EndGameCondition_LastHumanStanding",
                            TypeName = "LastHumanStanding",
                            IsEnabled = false
                        },
                        new EndGameConditionDto
                        {
                            DefinitionName = "EndGameCondition_Pollution",
                            TypeName = "Pollution",
                            IsEnabled = true,
                            ValueThreshold = 250f,
                            ThresholdType = "Pollution"
                        }
                    },
                    LastHumanStanding = new LastHumanStandingProgressDto
                    {
                        SovereignMajorEmpireCount = 2,
                        TotalMajorEmpireCount = 4,
                        VassalizedEmpireIndices = { 3 },
                        EliminatedEmpireIndices = { 2 },
                        PollutionTriggerEnabled = true,
                        GlobalPollutionStock = 180f,
                        GlobalPollutionThreshold = 250f
                    },
                    FinalRankingsAvailable = false
                };
                // Even if a buggy extractor filled ranking arrays mid-match, the renderers must withhold them.
                end.RankedEmpires.Add(new EndGameRankedEmpireDto
                {
                    EmpireIndex = 1,
                    EmpireName = "Iron Imperium",
                    Rank = 1,
                    FinalFame = 2010f,
                    IsAlive = true
                });
                end.RankedEmpires.Add(new EndGameRankedEmpireDto
                {
                    EmpireIndex = 0,
                    EmpireName = "Babylonians",
                    Rank = 2,
                    FinalFame = 1840f,
                    IsAlive = true,
                    IsSelf = true
                });
                end.FinalRankedEmpireIndexes.Add(1);
                end.FinalRankedEmpireIndexes.Add(0);
                return end;
            }

            var notEndedView = Batch2BaseView(0);
            notEndedView.Meta.EndGame = BuildNotEndedStatus();

            // (c) Military panel end-game block: enabled conditions are labeled as rule switches, rankings withheld.
            string panel = EnginePanelInspector.FormatEndGameStatusLine(notEndedView);
            Batch2AssertContains(panel, "### End-Game", "end-game panel block header");
            Batch2AssertContains(panel, "Status=`NotEnded`", "end-game panel status");
            Batch2AssertContains(panel, "Definition=`EndGameDefinition_TurnLimit`", "end-game panel active definition name");
            Batch2AssertContains(panel, "TurnLimit=`300`", "end-game panel turn limit");
            Batch2AssertContains(panel, "engine activation switch", "end-game panel must label condition rules as activation switches");
            Batch2AssertContains(panel, "NOT progress", "end-game panel must state enabled != progress");
            Batch2AssertContains(panel, "TurnLimit(BaseTurnLimit=300)[enabled=True]", "enabled TurnLimit rule rendering");
            Batch2AssertContains(panel, "LastHumanStanding[enabled=False]", "disabled condition must be listed as disabled, never as 'not met'");
            foreach (var privateFact in new[]{"sovereign=", "vassalized=[E3]", "eliminated=[E2]", "Last-Human-Standing"})
                Batch2AssertNotContains(panel, privateFact, "Private summary data cannot override public observations.");
            Batch2AssertContains(panel, "Archived global pollution=180/250", "Keep public pollution in older archives.");
            Batch2AssertContains(panel, "Final rankings & Final Fame are withheld until the engine reaches `EndGame`",
                "panel must explicitly withhold final rankings while the match is running");
            Batch2AssertNotContains(panel, "Final Rankings (engine-authoritative", "panel must not render mid-match final rankings.");
            Batch2AssertNotContains(panel, "IsMet", "end-game panel must never claim a condition is met (IsMetKnown=false).");

            // (d) [L2.3] prompt: engine-truth rules line + derived LHS progress, no rankings leak.
            string prompt = Batch2Prompt(notEndedView);
            string rulesLine = Batch2LineContaining(prompt, "- **End-Game Rules (engine truth)**");
            Assert(rulesLine.Length > 0, "[L2.3] must render the engine-truth end-game rules line when EndGame DTO data exists.");
            Batch2AssertContains(rulesLine, "Status=`NotEnded`", "[L2.3] end-game status");
            Batch2AssertContains(rulesLine, "TurnLimit=`300`", "[L2.3] end-game turn limit");
            Batch2AssertContains(rulesLine, "EnabledConditions=[", "[L2.3] enabled conditions list");
            Batch2AssertContains(rulesLine, "rule switch only, NOT progress", "[L2.3] activation-switch semantics");
            Batch2AssertContains(rulesLine, "DisabledConditions=[", "[L2.3] disabled conditions must be explicitly listed");
            Batch2AssertNotContains(rulesLine,"LHSProgress","A turn limit with pollution is not the Last Human Standing ruleset.");
            Batch2AssertNotContains(rulesLine,"SovereignMajors","Never trust the archived aggregate.");
            Batch2AssertContains(rulesLine,"Archived global pollution=180/250","Archived pollution remains accessible.");
            Batch2AssertNotContains(prompt, "FINAL RANKINGS", "[L2.3] prompt must not leak final rankings while status != EndGame.");
            Batch2AssertNotContains(prompt, "IsMet=", "[L2.3] prompt must never render a predicted condition satisfaction.");

            // (e) Genuine EndGame status: engine-authoritative final rankings ARE rendered.
            var endedView = Batch2BaseView(0);
            var endedStatus = BuildNotEndedStatus();
            endedStatus.EndGameStatus = "EndGame";
            endedStatus.FinalRankingsAvailable = true;
            endedView.Meta.EndGame = endedStatus;
            string endedPanel = EnginePanelInspector.FormatEndGameStatusLine(endedView);
            Batch2AssertContains(endedPanel, "**Final Rankings (engine-authoritative, only available after EndGame)**",
                "panel must render final rankings once the engine reached EndGame");
            Batch2AssertContains(endedPanel, "#1 E1 Iron Imperium Fame=`2010`", "panel final rank #1 + FinalFame");
            Batch2AssertContains(endedPanel, "#2 E0 Babylonians(You) Fame=`1840`", "panel final rank #2 with self marker");
            string endedPrompt = Batch2Prompt(endedView);
            Batch2AssertContains(endedPrompt, "FINAL RANKINGS (engine authoritative — only exposed because `Status=EndGame`)",
                "[L2.3] prompt must render the engine-authoritative final ranking line at EndGame");
            Batch2AssertContains(endedPrompt, "#1 E1", "[L2.3] final ranking #1 row");
            Batch2AssertContains(endedPrompt, "`2010` Fame", "[L2.3] final ranking FinalFame value");

            // (f) Status LastTurn with populated ranking arrays still withholds prompt rankings (no early outcome leak).
            // Note: FinalRankingsAvailable is contractually true only for engine-authoritative finals; a hypothetical
            // extractor bug setting it early is additionally gated by CanExposeFinalRankings in the [L2.3] prompt.
            var lastTurnView = Batch2BaseView(0);
            var lastTurnStatus = BuildNotEndedStatus();
            lastTurnStatus.EndGameStatus = "LastTurn";
            lastTurnStatus.FinalRankingsAvailable = true;
            lastTurnView.Meta.EndGame = lastTurnStatus;
            string lastTurnPrompt = Batch2Prompt(lastTurnView);
            Batch2AssertNotContains(lastTurnPrompt, "FINAL RANKINGS", "Status LastTurn must withhold final rankings even when arrays are populated.");

            var lastTurnRealisticView = Batch2BaseView(0);
            var lastTurnRealisticStatus = BuildNotEndedStatus();
            lastTurnRealisticStatus.EndGameStatus = "LastTurn";
            lastTurnRealisticStatus.FinalRankingsAvailable = false;
            lastTurnRealisticView.Meta.EndGame = lastTurnRealisticStatus;
            string lastTurnPanel = EnginePanelInspector.FormatEndGameStatusLine(lastTurnRealisticView);
            Batch2AssertNotContains(lastTurnPanel, "Final Rankings (engine-authoritative",
                "Status LastTurn without authoritative finals must withhold final rankings in the military panel.");
        });
    }
}
