using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Batch 3 (P1) regression suite part 2 (Tests #158-#165): the two new high-value actions
/// <c>change_unit_spawn_position</c> and <c>culture_transition</c> (+ <c>advance_era(defer=true)</c>).
/// Everything here is engine-free: DTO fixtures exercise the Orchestrator translator/validator/diff
/// verifier, the catalog/availability gates, the CliHost hard lock and the panel renderers; Bridge-side
/// own-only / order-construction guarantees are locked down with comment-aware source scans (the net472
/// plugin cannot be loaded by a unit test).
/// </summary>
public static partial class ArchitectureUnitTests
{
    private const int Batch3WorldWidth = 76;
    private const int Batch3WorldHeight = 43;

    private static void RunBatch3SpawnAndCultureTests(Action<string, Action> Run)
    {
        Run("158. Batch3 Spawn/Culture Static Tool Surface: Zone B Specs (RepeatableEditable), Shared UnitSpawnTypeNames Enum, 4-Empire Byte Parity & Fail-Closed DTO Defaults", () =>
        {
            // (a) change_unit_spawn_position is a Zone B dynamic RepeatableEditable tool with a static schema.
            Assert(TurnToolCatalog.AllSpecs.TryGetValue("change_unit_spawn_position", out var spawnSpec),
                "The catalog must expose the Batch 3 `change_unit_spawn_position` tool.");
            Assert(!spawnSpec!.IsFixedPanelTool, "change_unit_spawn_position must be Zone B (state-gated dynamic), not a fixed tool.");
            Assert(spawnSpec.Cardinality == ToolCardinalityKind.RepeatableEditable,
                $"change_unit_spawn_position must be RepeatableEditable (got {spawnSpec.Cardinality}).");
            Assert(spawnSpec.MaxCallsPerTurn == 4, $"change_unit_spawn_position max calls/turn must be 4 (got {spawnSpec.MaxCallsPerTurn}).");
            foreach (string parameter in new[] { "cityId", "spawnType", "x", "y", "tileIndex" })
                Assert(spawnSpec.ParameterNames.Contains(parameter), $"change_unit_spawn_position must expose `{parameter}`.");
            var spawnParameters = JsonSerializer.SerializeToElement(spawnSpec.OpenAiDefinition)
                .GetProperty("function").GetProperty("parameters");
            var spawnRequired = spawnParameters.GetProperty("required").EnumerateArray().Select(e => e.GetString()).ToList();
            Assert(spawnRequired.SequenceEqual(new[] { "cityId", "spawnType" }),
                $"change_unit_spawn_position `required` must be exactly [cityId, spawnType] (got: {string.Join(",", spawnRequired)}).");
            var spawnTypeEnum = spawnParameters.GetProperty("properties").GetProperty("spawnType").GetProperty("enum")
                .EnumerateArray().Select(e => e.GetString()).ToList();
            Assert(spawnTypeEnum.SequenceEqual(UnitSpawnTypeNames.All),
                "spawnType enum must equal the shared UnitSpawnTypeNames.All (byte-identical across empires).");

            // (b) culture_transition is a Zone B RepeatableEditable tool; advance_era is RepeatableEditable with defer.
            Assert(TurnToolCatalog.AllSpecs.TryGetValue("culture_transition", out var cultureSpec),
                "The catalog must expose the Batch 3 `culture_transition` tool.");
            Assert(!cultureSpec!.IsFixedPanelTool, "culture_transition must be Zone B (mounted only while a pending choice exists).");
            Assert(cultureSpec.Cardinality == ToolCardinalityKind.RepeatableEditable,
                $"culture_transition must be RepeatableEditable (got {cultureSpec.Cardinality}).");
            Assert(cultureSpec.ParameterNames.Contains("op") && cultureSpec.ParameterNames.Contains("target"),
                "culture_transition must require `op` and `target`.");
            var cultureParameters = JsonSerializer.SerializeToElement(cultureSpec.OpenAiDefinition)
                .GetProperty("function").GetProperty("parameters");
            var cultureRequired = cultureParameters.GetProperty("required").EnumerateArray().Select(e => e.GetString()).ToList();
            Assert(cultureRequired.SequenceEqual(new[] { "op", "target" }), "culture_transition must explicitly bind the pending target.");
            var opEnum = cultureParameters.GetProperty("properties").GetProperty("op").GetProperty("enum")
                .EnumerateArray().Select(e => e.GetString()).ToList();
            Assert(opEnum.SequenceEqual(new[] { "confirm", "cancel" }), "culture_transition op enum must be [confirm, cancel].");

            var advanceSpec = TurnToolCatalog.AllSpecs["advance_era"];
            Assert(advanceSpec.Cardinality == ToolCardinalityKind.RepeatableEditable,
                "advance_era must be RepeatableEditable for the Batch 3 adopt -> cancel -> adopt -> confirm sequence.");
            Assert(advanceSpec.ParameterNames.Contains("defer"),
                "advance_era must expose the Batch 3 `defer` parameter (reserve without confirming).");
            Assert(advanceSpec.ShortDescription.Contains("culture_transition", StringComparison.Ordinal),
                "advance_era description must explain the defer -> culture_transition contract.");

            // (c) Four-empire byte-identical schemas (no per-empire enum/default drift) + availability is the only gate.
            string? baselineSpawnJson = null;
            string? baselineCultureJson = null;
            for (int empire = 0; empire < 4; empire++)
            {
                var view = Batch2BaseView(empire);
                view.Meta.BridgeVersion = "0.6.3";
                Batch3SeedSpawnCity(view);
                Batch3SeedPendingCulture(view, confirmed: false);
                var palette = TurnToolCatalog.EvaluateDynamicPalette(view, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                Assert(palette.ActiveToolNames.Contains("change_unit_spawn_position"),
                    $"E{empire}: change_unit_spawn_position must mount when a READY alternative spawn pin exists.");
                Assert(palette.ActiveToolNames.Contains("culture_transition"),
                    $"E{empire}: culture_transition must mount while a next-Era culture choice is pending-unconfirmed.");
                string spawnJson = palette.OpenAiTools.Select(Batch2Serialize)
                    .First(json => json.Contains("\"name\":\"change_unit_spawn_position\"", StringComparison.Ordinal));
                string cultureJson = palette.OpenAiTools.Select(Batch2Serialize)
                    .First(json => json.Contains("\"name\":\"culture_transition\"", StringComparison.Ordinal));
                baselineSpawnJson ??= spawnJson;
                baselineCultureJson ??= cultureJson;
                Assert(spawnJson == baselineSpawnJson, $"E{empire}: change_unit_spawn_position schema must be byte-identical across the four empires.");
                Assert(cultureJson == baselineCultureJson, $"E{empire}: culture_transition schema must be byte-identical across the four empires.");
            }

            // (d) Shared spawn-type enum + fail-closed DTO defaults (old Bridge snapshots => no fabricated slots/pins).
            Assert(UnitSpawnTypeNames.All.Count == 4 &&
                   UnitSpawnTypeNames.All.SequenceEqual(new[] { "Land", "Maritime", "Air", "Missile" }),
                "UnitSpawnTypeNames.All must list the 4 engine spawn types in stable order (None/Count excluded).");
            foreach (string valid in new[] { "Land", "land", " MARITIME ", "Air", "missile" })
                Assert(UnitSpawnTypeNames.IsValid(valid), $"UnitSpawnTypeNames.IsValid must accept `{valid}` case-insensitively.");
            foreach (string invalid in new[] { "", "None", "Count", "Naval" })
                Assert(!UnitSpawnTypeNames.IsValid(invalid), $"UnitSpawnTypeNames.IsValid must reject `{invalid}` (engine sentinels are not selectable).");

            var spawnDto = new AvailableSpawnDto();
            Assert(spawnDto.TileIndex == -1 && spawnDto.Column == 0 && spawnDto.Row == 0 &&
                   spawnDto.UnitSpawnType.Length == 0 && spawnDto.FailureFlags.Length == 0 &&
                   !spawnDto.IsSelected && !spawnDto.CanSelectNow,
                "AvailableSpawnDto must default fail-closed (tile -1, empty flags, IsSelected/CanSelectNow=false).");
            var slotDto = new UnitSpawnSlotDto();
            Assert(slotDto.UnitSpawnType.Length == 0 && !slotDto.HasSpawnPoint && slotDto.TileIndex == -1 &&
                   slotDto.Column == -1 && slotDto.Row == -1 && !slotDto.IsSelected && !slotDto.CanSelectNow &&
                   !slotDto.IsValidForSelection && slotDto.FailureFlags.Length == 0 && slotDto.UnlockSource.Length == 0 &&
                   !slotDto.HasAvailableUnitToBuild,
                "UnitSpawnSlotDto must default fail-closed (-1 / empty / false, never a fabricated spawn position).");
            var choiceDto = new NextFactionChoiceDto();
            Assert(choiceDto.NextFactionName.Length == 0 && choiceDto.NextFactionDisplayName.Length == 0 &&
                   !choiceDto.IsChosen && choiceDto.IsConfirmed==null && choiceDto.CanConfirm==null && choiceDto.CanCancel==null &&
                   choiceDto.FailureFlags==null && choiceDto.UnlockRequirement==null &&
                   choiceDto.PendingSinceTurn==null && choiceDto.FirstObservedPendingTurn==null && !choiceDto.HasPendingConfirmation(),
                "NextFactionChoiceDto must default fail-closed (nothing chosen/confirmed, unavailable turn and validation flags).");
            Assert(new NextFactionChoiceDto { IsChosen = true, IsConfirmed = false }.HasPendingConfirmation() &&
                   !new NextFactionChoiceDto { IsChosen = true, IsConfirmed = true }.HasPendingConfirmation() &&
                   !new NextFactionChoiceDto { IsChosen = false, IsConfirmed = false }.HasPendingConfirmation(),
                "HasPendingConfirmation must be exactly `IsChosen && !IsConfirmed` (engine validator truth table).");
        });

        Run("159. Batch3 change_unit_spawn_position Translator: x/y, column/row & tileIndex Resolution, Own-City/Status Gate, SpawnType Normalization/Aliases & Bridge Action Mapping", () =>
        {
            // (a) x/y and column/row both resolve to tileIndex = y*WorldWidth+x and map the Bridge parameters.
            var view = Batch3SpawnView();
            var (xyError, xyCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("spawn-xy", "change_unit_spawn_position",
                Batch3Args(("cityId", "791"), ("spawnType", "Land"), ("x", "22"), ("y", "15")), view);
            Assert(xyError == null && xyCmd != null, $"A READY Land pin at (22,15) must translate (error: {xyError}).");
            Assert(xyCmd!.ActionType == "change_unit_spawn_position",
                $"The Bridge action must be `change_unit_spawn_position` (got `{xyCmd.ActionType}`).");
            Assert(xyCmd.Parameters["settlementGuid"] == "791" && xyCmd.Parameters["spawnType"] == "Land" &&
                   xyCmd.Parameters["tileIndex"] == (15 * Batch3WorldWidth + 22).ToString(),
                "The ordinates must map to settlementGuid/spawnType/tileIndex exactly.");

            var (directError, directCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("spawn-tile", "change_unit_spawn_position",
                Batch3Args(("settlementGuid", "791"), ("unitSpawnType", "land"), ("tileIndex", "1162")), view);
            Assert(directError == null && directCmd != null, $"A direct tileIndex call must translate (error: {directError}).");
            Assert(directCmd!.Parameters["spawnType"] == "Land" && directCmd.Parameters["tileIndex"] == "1162",
                "tileIndex must be accepted directly and spawnType must normalize to the canonical `Land` casing.");

            var (columnError, columnCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("spawn-col", "change_unit_spawn_position",
                Batch3Args(("cityGuid", "791"), ("spawn", "LAND"), ("column", "22"), ("row", "15")), view);
            Assert(columnError == null && columnCmd != null, $"A column/row (cityGuid/spawn aliases) call must translate (error: {columnError}).");
            Assert(columnCmd!.Parameters["settlementGuid"] == "791" && columnCmd.Parameters["spawnType"] == "Land" &&
                   columnCmd.Parameters["tileIndex"] == "1162",
                "Alias parameters must resolve to the same canonical Bridge command.");

            // (b) Own-City + Status=City gate (human UI parity: Outposts/Camps cannot re-point spawn).
            var (notOwnError, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("spawn-foreign", "change_unit_spawn_position",
                Batch3Args(("cityId", "999"), ("spawnType", "Land"), ("x", "22"), ("y", "15")), view);
            Assert(notOwnError != null && notOwnError.Contains("NotOwnCity", StringComparison.Ordinal),
                "A foreign/unknown cityId must be rejected with NotOwnCity.");
            var outpostView = Batch3SpawnView();
            outpostView.Settlements[0].Status = "Camp";
            var (outpostError, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("spawn-outpost", "change_unit_spawn_position",
                Batch3Args(("cityId", "791"), ("spawnType", "Land"), ("x", "22"), ("y", "15")), outpostView);
            Assert(outpostError != null && outpostError.Contains("CannotChangeSpawnOnOutpost", StringComparison.Ordinal),
                "A non-City settlement must be rejected with CannotChangeSpawnOnOutpost.");
            var (missingCityError, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("spawn-nocity", "change_unit_spawn_position",
                Batch3Args(("spawnType", "Land"), ("x", "22"), ("y", "15")), view);
            Assert(missingCityError != null && missingCityError.Contains("MissingCityId", StringComparison.Ordinal),
                "An omitted cityId must be rejected with MissingCityId.");
            var (invalidCityError, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("spawn-badcity", "change_unit_spawn_position",
                Batch3Args(("cityId", "abc"), ("spawnType", "Land"), ("x", "22"), ("y", "15")), view);
            Assert(invalidCityError != null && invalidCityError.Contains("InvalidCityId", StringComparison.Ordinal),
                "A non-numeric cityId must be rejected with InvalidCityId.");

            // (c) Spawn type validation + coordinate validation.
            var (missingTypeError, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("spawn-notype", "change_unit_spawn_position",
                Batch3Args(("cityId", "791"), ("x", "22"), ("y", "15")), view);
            Assert(missingTypeError != null && missingTypeError.Contains("MissingSpawnType", StringComparison.Ordinal),
                "An omitted spawnType must be rejected with MissingSpawnType.");
            var (invalidTypeError, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("spawn-badtype", "change_unit_spawn_position",
                Batch3Args(("cityId", "791"), ("spawnType", "Naval"), ("x", "22"), ("y", "15")), view);
            Assert(invalidTypeError != null && invalidTypeError.Contains("InvalidSpawnType", StringComparison.Ordinal) &&
                   invalidTypeError.Contains("Land|Maritime|Air|Missile", StringComparison.Ordinal),
                "An invalid spawnType must be rejected with InvalidSpawnType and the accepted enum list.");
            var (missingCoordError, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("spawn-nocoord", "change_unit_spawn_position",
                Batch3Args(("cityId", "791"), ("spawnType", "Land")), view);
            Assert(missingCoordError != null && missingCoordError.Contains("MissingCoordinates", StringComparison.Ordinal),
                "An omitted target coordinate must be rejected with MissingCoordinates.");
            var (halfCoordError, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("spawn-half", "change_unit_spawn_position",
                Batch3Args(("cityId", "791"), ("spawnType", "Land"), ("x", "22")), view);
            Assert(halfCoordError != null && halfCoordError.Contains("IncompleteCoordinates", StringComparison.Ordinal),
                "A half-given coordinate pair must be rejected with IncompleteCoordinates instead of a silent guess.");
            var (outOfBoundsError, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("spawn-oob", "change_unit_spawn_position",
                Batch3Args(("cityId", "791"), ("spawnType", "Land"), ("x", "999"), ("y", "15")), view);
            Assert(outOfBoundsError != null && outOfBoundsError.Contains("OutOfBounds", StringComparison.Ordinal),
                "An out-of-map coordinate must be rejected with OutOfBounds.");

            // (d) Old-Bridge / missing-fact paths fail closed with concrete diagnostics (never a blind order).
            var legacyView = Batch2BaseView(0);
            legacyView.Meta.BridgeVersion = "0.6.2";
            var (legacyError, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("spawn-oldbridge", "change_unit_spawn_position",
                Batch3Args(("cityId", "791"), ("spawnType", "Land"), ("x", "22"), ("y", "15")), legacyView);
            Assert(legacyError != null && legacyError.Contains("BridgeLacksSpawnFacts", StringComparison.Ordinal),
                "An old Bridge snapshot without spawn facts must fail closed with BridgeLacksSpawnFacts.");
            var noDistrictView = Batch3SpawnView();
            noDistrictView.Settlements[0].UnitSpawnSlots = new List<UnitSpawnSlotDto>
            {
                new() { UnitSpawnType = "Maritime", HasSpawnPoint = true, TileIndex = 2000, Column = 24, Row = 26, IsSelected = true }
            };
            noDistrictView.Settlements[0].AvailableSpawns = new List<AvailableSpawnDto>
            {
                new() { TileIndex = 2000, Column = 24, Row = 26, UnitSpawnType = "Maritime", FailureFlags = "None", IsSelected = true, CanSelectNow = true }
            };
            var (noDistrictError, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("spawn-nodistrict", "change_unit_spawn_position",
                Batch3Args(("cityId", "791"), ("spawnType", "Land"), ("x", "22"), ("y", "15")), noDistrictView);
            Assert(noDistrictError != null && noDistrictError.Contains("NoSpawnDistrictForType", StringComparison.Ordinal),
                "A spawn type with no spawn-capable district must be rejected with NoSpawnDistrictForType.");
        });

        Run("160. Batch3 change_unit_spawn_position Candidate Gate: Not-Selectable / Already-Selected / Blocked-Flag Diagnostics with Engine Failure-Flag Hints (Offline DTO Evidence)", () =>
        {
            var view = Batch3SpawnView();

            // (a) A tile that is not an engine-offered candidate for this City/type: the live candidate list is echoed.
            var (notCandidateError, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("spawn-notcand", "change_unit_spawn_position",
                Batch3Args(("cityId", "791"), ("spawnType", "Land"), ("x", "30"), ("y", "20")), view);
            Assert(notCandidateError != null && notCandidateError.Contains("SpawnPointNotSelectable", StringComparison.Ordinal) &&
                   notCandidateError.Contains("READY", StringComparison.Ordinal) &&
                   notCandidateError.Contains("CURRENT", StringComparison.Ordinal),
                "A non-candidate tile must be rejected with SpawnPointNotSelectable plus the live READY/CURRENT pin list.");

            // (b) Re-pointing onto the already-selected pin is a no-op order and must be rejected pre-flight.
            var (alreadyError, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("spawn-same", "change_unit_spawn_position",
                Batch3Args(("cityId", "791"), ("spawnType", "Land"), ("x", "20"), ("y", "15")), view);
            Assert(alreadyError != null && alreadyError.Contains("SpawnPointAlreadySelected", StringComparison.Ordinal),
                "The currently selected spawn pin must be rejected with SpawnPointAlreadySelected.");

            // (c) Engine-blocked candidate: the exact engine failure flags + a concrete next step are surfaced.
            var blockedView = Batch3SpawnView();
            blockedView.Settlements[0].AvailableSpawns[1].CanSelectNow = false;
            blockedView.Settlements[0].AvailableSpawns[1].FailureFlags = "SpawnLocationIsOccupied";
            var (blockedError, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("spawn-blocked", "change_unit_spawn_position",
                Batch3Args(("cityId", "791"), ("spawnType", "Land"), ("x", "22"), ("y", "15")), blockedView);
            Assert(blockedError != null && blockedError.Contains("SpawnPointBlocked", StringComparison.Ordinal) &&
                   blockedError.Contains("SpawnLocationIsOccupied", StringComparison.Ordinal) &&
                   blockedError.Contains("move the blocking army", StringComparison.Ordinal),
                "An engine-blocked candidate must echo FailureFlags plus the flag-specific next step.");

            // (d) Spawn failure-flag → next-step mapping is deterministic and covers the engine mask vocabulary.
            var flagHints = new (string Flags, string ExpectedFragment)[]
            {
                ("SpawnLocationIsOccupied", "move the blocking army"),
                ("1024", "move the blocking army"),
                ("SpawnLocationOutsideBesiegedMainBorough", "besieged main borough"),
                ("NoNavalSpawnPointAvailable", "Harbor"),
                ("NotASpawnDistrict", "not a valid spawn district"),
                ("ConstructionInsideBattle", "battle")
            };
            foreach (var (flags, expected) in flagHints)
            {
                string hint = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler.DescribeSpawnFailureFlags(flags);
                Assert(hint.Contains(expected, StringComparison.OrdinalIgnoreCase),
                    $"DescribeSpawnFailureFlags(`{flags}`) must explain the engine flag (got: {hint}).");
            }
            Assert(SimulationOrderToolHandler.DescribeSpawnFailureFlags("None").Contains("selectable", StringComparison.OrdinalIgnoreCase),
                "DescribeSpawnFailureFlags(None) must state the engine reports the pin selectable.");
            Assert(SimulationOrderToolHandler.FormatSpawnCoord(new AvailableSpawnDto { TileIndex = 1162, Column = 22, Row = 15 })
                    .Contains("(22,15)[tile#1162]", StringComparison.Ordinal),
                "FormatSpawnCoord must render exact (column,row)[tile#index] evidence.");
        });

        Run("161. Batch3 culture_transition / advance_era(defer) Translator: adopt->confirm|cancel Bridge Mapping, Invalid Op Rejection, Intent Target Audit & Legacy One-Shot Paths Unchanged", () =>
        {
            var view = Batch2BaseView(0);

            // (a) confirm/cancel map to the two dedicated Bridge actions.
            var (confirmError, confirmCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("cult-confirm", "culture_transition",
                Batch3Args(("op", "confirm"),("target","Culture_Era3_A")), view);
            Assert(confirmError == null && confirmCmd != null && confirmCmd.ActionType == "confirm_culture_change",
                $"culture_transition(op=confirm) must map to `confirm_culture_change` (got `{confirmCmd?.ActionType}`, error: {confirmError}).");
            var (cancelError, cancelCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("cult-cancel", "culture_transition",
                Batch3Args(("op", "CANCEL"),("target","Culture_Era3_A")), view);
            Assert(cancelError == null && cancelCmd != null && cancelCmd.ActionType == "cancel_culture_change",
                $"culture_transition(op=cancel) must map to `cancel_culture_change` case-insensitively (got `{cancelCmd?.ActionType}`).");
            var (invalidOpError, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("cult-bad", "culture_transition",
                Batch3Args(("op", "adopt")), view);
            Assert(invalidOpError != null && invalidOpError.Contains("InvalidCultureOp", StringComparison.Ordinal),
                "An invalid culture_transition op must be rejected with InvalidCultureOp (never guessed).");
            var (missingOpError, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("cult-none", "culture_transition",
                Batch3Args(), view);
            Assert(missingOpError != null && missingOpError.Contains("InvalidCultureOp", StringComparison.Ordinal),
                "An omitted culture_transition op must be rejected with InvalidCultureOp.");

            // (b) Required target is forwarded as an intent/audit check (`expectedCulture`), not as the culture source.
            var (targetError, targetCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("cult-target", "culture_transition",
                Batch3Args(("op", "confirm"), ("target", "Culture_Era3_A")), view);
            Assert(targetError == null && targetCmd != null &&
                   targetCmd.Parameters["expectedCulture"] == "Culture_Era3_A",
                "culture_transition(target=...) must forward `expectedCulture` for the mismatch pre-flight.");

            // (c) advance_era(defer=true) adopts/reserves without confirming; the legacy one-shot paths stay byte-compatible.
            var (deferError, deferCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("era-defer", "advance_era",
                Batch3Args(("culture", "Culture_Era3_A"), ("defer", "true")), view);
            Assert(deferError == null && deferCmd != null && deferCmd.ActionType == "adopt_culture" &&
                   deferCmd.Parameters["factionName"] == "Culture_Era3_A",
                $"advance_era(defer=true) must map to the non-confirming `adopt_culture` (got `{deferCmd?.ActionType}`).");
            var (legacyError, legacyCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("era-legacy", "advance_era",
                Batch3Args(("culture", "Culture_Era3_A")), view);
            Assert(legacyError?.Contains("CultureConfirmationRequired")==true && legacyCmd==null,
                "Missing defer cannot confirm an irreversible culture transition.");
            view.EraAndCulture.CurrentFactionName="CurrentlyObserved";
            foreach (var defer in new[]{"true","false"})
            {
                var choice=SimulationOrderToolHandler.TranslateToBridgeCommand("t","advance_era",
                    Batch3Args(("transcend","true"),("defer",defer)),view);
                Assert(choice.Cmd?.ActionType=="transcend_culture" &&
                    choice.Cmd.Parameters["factionName"]=="CurrentlyObserved" &&
                    choice.Cmd.Parameters["confirm"]==(defer=="true"?"false":"true"),"Changed transcend intent.");
            }
            foreach (var bad in new[]{"","yes","0","1","truee"})
            {
                Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("bad","advance_era",
                    Batch3Args(("culture","Culture_Era3_A"),("defer",bad)),view).Cmd==null,"Malformed defer.");
                Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("bad","advance_era",
                    Batch3Args(("culture","Culture_Era3_A"),("transcend",bad),("defer","false")),view).Cmd==null,"Malformed transcend.");
            }
            var (noCultureError, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("era-none", "advance_era",
                Batch3Args(("defer", "true")), view);
            Assert(noCultureError != null && noCultureError.Contains("MissingCulture", StringComparison.Ordinal),
                "advance_era(defer=true) without a culture/transcend must fail with MissingCulture.");

            // (d) Both actions are registered on the simulation handler + counted as next-frame orders in the source.
            var handler = new SimulationOrderToolHandler();
            Assert(handler.HandledTools.Contains("change_unit_spawn_position") &&
                   handler.HandledTools.Contains("culture_transition"),
                "SimulationOrderToolHandler must own both Batch 3 action tools.");
            string handlerSource = File.ReadAllText(Path.Combine(Batch2RepoRoot, "src", "HumankindArena.Orchestrator",
                "Tools", "Simulation", "SimulationOrderToolHandler.cs"));
            Batch2AssertContains(handlerSource, "isNextFrameOrder", "spawn/culture orders must use the next-frame settle window before diff verification");
            Batch2AssertContains(handlerSource, "\"change_unit_spawn_position\" or \"adopt_culture\"", "the next-frame order list must include the Batch 3 actions");
            string bridgeOrders = StripCSharpComments(File.ReadAllText(Path.Combine(Batch2RepoRoot, "src", "HumankindLLMBridge",
                "Orders", "ProgressionAndEventsOrders.cs")));
            Batch2AssertContains(bridgeOrders, "new OrderChangeFaction", "the Bridge must construct OrderChangeFaction for adopt/evolve");
            Batch2AssertContains(bridgeOrders,"ConfirmFactionChange=confirm","Forward the explicitly requested confirmation flag.");
            Batch2AssertContains(bridgeOrders,"RequireBool(p,confirm)","Missing or malformed confirmation must fail before dispatch.");
            Batch2AssertContains(bridgeOrders, "new OrderConfirmChangeFaction()", "confirm_culture_change must post OrderConfirmChangeFaction");
            Batch2AssertContains(bridgeOrders, "new OrderCancelChangeFaction()", "cancel_culture_change must post OrderCancelChangeFaction");
        });

        Run("162. Batch3 Culture State Machine Pre-Flight Validator: Pending/Confirmed/Unlocked Gating, Culture Availability, Target Mismatch & No-Pending Diagnostics (Engine Validator Truth Table)", () =>
        {
            // (a) Legal window: chosen && !confirmed => both confirm and cancel pass the 0ms pre-flight.
            var pendingView = Batch3PendingCultureView(confirmed: false);
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(
                    Batch3CultureCommand("confirm_culture_change", ("expectedCulture", "Culture_Era3_A")), pendingView) == null,
                "A pending unconfirmed choice must accept culture_transition(op=confirm).");
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(
                    Batch3CultureCommand("cancel_culture_change", ("expectedCulture", "Culture_Era3_A")), pendingView) == null,
                "A pending unconfirmed choice must accept culture_transition(op=cancel).");

            // (b) adopt_culture is rejected while a choice is pending (human UI shows the confirmation view, not the gallery).
            string? pendingAdoptError = SimulationOrderToolHandler.ValidateAgainstLiveState(
                Batch3CultureCommand("adopt_culture", ("factionName", "Culture_Era3_B")), pendingView);
            Assert(pendingAdoptError != null && pendingAdoptError.Contains("PendingCultureConfirmation", StringComparison.Ordinal),
                "adopt_culture must be pre-flight rejected while an unconfirmed choice is pending.");

            // (c) After confirmation cancel/confirm are illegal (engine + human UI parity).
            var confirmedView = Batch3PendingCultureView(confirmed: true);
            string? confirmedConfirmError = SimulationOrderToolHandler.ValidateAgainstLiveState(
                Batch3CultureCommand("confirm_culture_change"), confirmedView);
            Assert(confirmedConfirmError != null && confirmedConfirmError.Contains("CultureAlreadyConfirmed", StringComparison.Ordinal),
                "confirm after confirmation must be rejected with CultureAlreadyConfirmed.");
            string? confirmedCancelError = SimulationOrderToolHandler.ValidateAgainstLiveState(
                Batch3CultureCommand("cancel_culture_change"), confirmedView);
            Assert(confirmedCancelError != null && confirmedCancelError.Contains("CultureAlreadyConfirmed", StringComparison.Ordinal),
                "cancel after confirmation must be rejected with CultureAlreadyConfirmed (engine validator requires unconfirmed).");
            string? confirmedAdoptError = SimulationOrderToolHandler.ValidateAgainstLiveState(
                Batch3CultureCommand("adopt_culture", ("factionName", "Culture_Era3_B")), confirmedView);
            Assert(confirmedAdoptError != null && confirmedAdoptError.Contains("NextEraAlreadyConfirmed", StringComparison.Ordinal),
                "adopt_culture after confirmation must be rejected with NextEraAlreadyConfirmed (no silent overwrite).");

            // (d) No pending choice: confirm/cancel fail closed with distinct next steps.
            var noPendingView = Batch2BaseView(0);
            noPendingView.Meta.BridgeVersion = "0.6.3";
            string? noPendingConfirm = SimulationOrderToolHandler.ValidateAgainstLiveState(
                Batch3CultureCommand("confirm_culture_change"), noPendingView);
            Assert(noPendingConfirm != null && noPendingConfirm.Contains("NoPendingCultureToConfirm", StringComparison.Ordinal) &&
                   noPendingConfirm.Contains("defer=true", StringComparison.Ordinal),
                "confirm without a pending choice must fail with NoPendingCultureToConfirm and the defer=true next step.");
            string? noPendingCancel = SimulationOrderToolHandler.ValidateAgainstLiveState(
                Batch3CultureCommand("cancel_culture_change"), noPendingView);
            Assert(noPendingCancel != null && noPendingCancel.Contains("NothingToCancel", StringComparison.Ordinal),
                "cancel without a pending choice must fail with NothingToCancel.");

            // (e) Target mismatch: the supplied intent name must match the currently pending culture.
            string? mismatchError = SimulationOrderToolHandler.ValidateAgainstLiveState(
                Batch3CultureCommand("confirm_culture_change", ("expectedCulture", "Culture_Era3_WRONG")), pendingView);
            Assert(mismatchError != null && mismatchError.Contains("TargetMismatch", StringComparison.Ordinal) &&
                   mismatchError.Contains("Culture_Era3_A", StringComparison.Ordinal),
                "A mismatched target must be rejected with TargetMismatch naming the actual pending culture.");

            // (f) Era gate + culture availability ordering for the adopt path.
            var lockedView = Batch3PendingCultureView(confirmed: false);
            lockedView.EraAndCulture.HasChosenNextFaction = false;
            lockedView.EraAndCulture.IsNextFactionConfirmed = false;
            lockedView.EraAndCulture.NextFactionName = string.Empty;
            lockedView.EraAndCulture.NextFactionChoice = new NextFactionChoiceDto();
            lockedView.EraAndCulture.IsNextEraUnlocked = false;
            lockedView.EraAndCulture.EraStarsEarned = 2;
            lockedView.EraAndCulture.EraStarsRequired = 7;
            string? lockedError = SimulationOrderToolHandler.ValidateAgainstLiveState(
                Batch3CultureCommand("adopt_culture", ("factionName", "Culture_Era3_A")), lockedView);
            Assert(lockedError != null && lockedError.Contains("NextEraLocked", StringComparison.Ordinal) &&
                   lockedError.Contains("2/7", StringComparison.Ordinal),
                "adopt_culture before the Era-Star unlock must be rejected with NextEraLocked + the exact star count.");

            var unavailableView = Batch3PendingCultureView(confirmed: false);
            unavailableView.EraAndCulture.HasChosenNextFaction = false;
            unavailableView.EraAndCulture.IsNextFactionConfirmed = false;
            unavailableView.EraAndCulture.NextFactionName = string.Empty;
            unavailableView.EraAndCulture.NextFactionChoice = new NextFactionChoiceDto();
            unavailableView.EraAndCulture.IsNextEraUnlocked = true;
            unavailableView.EraAndCulture.NextEraCultureOptions = new List<NextCultureOptionDto>
            {
                new() { FactionName = "Culture_Era3_A", LocalizedName = "Culture A", IsAvailable = false },
                new() { FactionName = "Culture_Era3_C", LocalizedName = "Culture C", IsAvailable = true }
            };
            string? unavailableError = SimulationOrderToolHandler.ValidateAgainstLiveState(
                Batch3CultureCommand("adopt_culture", ("factionName", "Culture_Era3_A")), unavailableView);
            Assert(unavailableError != null && unavailableError.Contains("CultureUnavailable", StringComparison.Ordinal) &&
                   unavailableError.Contains("Culture_Era3_C", StringComparison.Ordinal),
                "An unavailable/claimed culture must be rejected with CultureUnavailable plus the remaining live options.");

            var option=unavailableView.EraAndCulture.NextEraCultureOptions[0];
            option.Status="LockedByEraStars";
            string? Check()=>SimulationOrderToolHandler.ValidateAgainstLiveState(
                Batch3CultureCommand("adopt_culture",("factionName","Culture_Era3_A")),unavailableView);
            string reason=Check()!;
            Assert(reason.Contains("LockedByEraStars") && reason.Contains("Culture_Era3_C") &&
                !reason.Contains("already claimed") && !reason.Contains("Locked by E"),
                "A lock was inferred from an unrelated status.");
            option.Status=null;
            Assert(!Check()!.Contains("Status="),"An absent status was manufactured.");
            option.IsAvailable=true;
            unavailableView.EraAndCulture.NextEraCultureOptions.Add(new(){FactionName="CULTURE_ERA3_A",IsAvailable=true});
            string ambiguous=Check()!;
            Assert(ambiguous.Contains("No unique") && !ambiguous.Contains("Era3_A") && !ambiguous.Contains("ERA3_A"),
                "An ambiguous current row was forwarded or suggested.");
            var exact=Batch2BaseView(0);exact.EraAndCulture.CurrentFactionName="Current";
            Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("evolve","advance_era",
                    Batch3Args(("culture","Culture_Era3_A"),("defer","false")),exact).Cmd?.ActionType=="evolve_culture" &&
                SimulationOrderToolHandler.TranslateToBridgeCommand("keep","advance_era",
                    Batch3Args(("transcend","true"),("defer","false")),exact).Cmd?.Parameters["factionName"]=="Current",
                "Explicit immediate advance lost the requested culture.");
        });

        Run("163. Batch3 Actionability Gates: change_unit_spawn_position Mounts Only On READY+Alternative Pin, culture_transition Only While Pending, advance_era Hidden While Pending & V063 Version Gate (Fail-Closed)", () =>
        {
            // (a) Bridge version gate: every Batch 3 Zone B tool stays hidden for old/unknown Bridges.
            var legacyView = Batch2BaseView(0);
            legacyView.Meta.BridgeVersion = "0.6.2";
            Batch3SeedSpawnCity(legacyView);
            Batch3SeedPendingCulture(legacyView, confirmed: false);
            Assert(!ActionAvailabilityEvaluator.SupportsV063(legacyView) &&
                   ActionAvailabilityEvaluator.SupportsV063(new EmpireCompleteHumanView { Meta = { BridgeVersion = "0.6.3" } }),
                "SupportsV063 must accept exactly Bridge >= 0.6.3 (empty/old versions fail closed).");
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("change_unit_spawn_position", legacyView).Reason
                       .StartsWith("RequiresBridgeV063", StringComparison.Ordinal),
                "change_unit_spawn_position must be hidden with RequiresBridgeV063 on an old Bridge.");
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("culture_transition", legacyView).Reason
                       .StartsWith("RequiresBridgeV063", StringComparison.Ordinal),
                "culture_transition must be hidden with RequiresBridgeV063 on an old Bridge.");

            // (b) change_unit_spawn_position: mounted only when a READY slot AND an unselected READY alternative exist.
            var spawnView = Batch3SpawnView();
            var (spawnAvail, spawnReason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("change_unit_spawn_position", spawnView);
            Assert(spawnAvail && spawnReason.Contains("HasAlternativeReadySpawnPoint(cityId=791", StringComparison.Ordinal) &&
                   spawnReason.Contains("READY=Land", StringComparison.Ordinal),
                $"A READY alternative pin must mount change_unit_spawn_position with exact evidence (got: {spawnReason}).");
            Assert(ActionAvailabilityEvaluator.SummarizeReadySpawnSlotTypes(spawnView.Settlements[0]) == "Land",
                "SummarizeReadySpawnSlotTypes must name the READY spawn types.");
            var onlySelectedView = Batch3SpawnView();
            onlySelectedView.Settlements[0].AvailableSpawns.RemoveAt(1);
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("change_unit_spawn_position", onlySelectedView).IsAvailable,
                "A City whose only READY pin is already selected must not mount change_unit_spawn_position (no-op order).");
            var noSlotsView = Batch2BaseView(0);
            noSlotsView.Meta.BridgeVersion = "0.6.3";
            var noSlotsAvailability = ActionAvailabilityEvaluator.EvaluateToolAvailability("change_unit_spawn_position", noSlotsView);
            Assert(!noSlotsAvailability.IsAvailable && noSlotsAvailability.Reason.Contains("BridgeLacksSpawnFacts", StringComparison.Ordinal),
                "A snapshot without spawn-slot/pin facts must hide the tool with BridgeLacksSpawnFacts.");
            var blockedPinsView = Batch3SpawnView();
            foreach (var pin in blockedPinsView.Settlements[0].AvailableSpawns) pin.CanSelectNow = false;
            foreach (var slot in blockedPinsView.Settlements[0].UnitSpawnSlots) slot.CanSelectNow = false;
            var blockedAvailability = ActionAvailabilityEvaluator.EvaluateToolAvailability("change_unit_spawn_position", blockedPinsView);
            Assert(!blockedAvailability.IsAvailable && blockedAvailability.Reason.Contains("AllSpawnPinsBlocked", StringComparison.Ordinal),
                "A City whose spawn pins all carry engine failure flags must hide the tool with AllSpawnPinsBlocked.");

            // (c) culture_transition: mounted exactly inside the chosen && !confirmed window.
            var pendingView = Batch3PendingCultureView(confirmed: false);
            var (pendingAvail, pendingReason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("culture_transition", pendingView);
            Assert(pendingAvail && pendingReason.Contains("ops=confirm|cancel", StringComparison.Ordinal) &&
                   pendingReason.Contains("Culture=Culture_Era3_A", StringComparison.Ordinal),
                $"A pending unconfirmed choice must mount culture_transition with the op hint + culture name (got: {pendingReason}).");
            var confirmedView = Batch3PendingCultureView(confirmed: true);
            var confirmedAvailability = ActionAvailabilityEvaluator.EvaluateToolAvailability("culture_transition", confirmedView);
            Assert(!confirmedAvailability.IsAvailable && confirmedAvailability.Reason.Contains("NextEraAlreadyConfirmed", StringComparison.Ordinal),
                "A confirmed choice must hide culture_transition with NextEraAlreadyConfirmed.");
            var noPendingView = Batch2BaseView(0);
            noPendingView.Meta.BridgeVersion = "0.6.3";
            var noPendingAvailability = ActionAvailabilityEvaluator.EvaluateToolAvailability("culture_transition", noPendingView);
            Assert(!noPendingAvailability.IsAvailable && noPendingAvailability.Reason.Contains("NoPendingUnconfirmedCulture", StringComparison.Ordinal),
                "No pending choice must hide culture_transition with NoPendingUnconfirmedCulture.");

            // (d) advance_era is hidden while a defer is unresolved and remounts only after confirm/cancel.
            var pendingEra = ActionAvailabilityEvaluator.EvaluateToolAvailability("advance_era", pendingView);
            Assert(!pendingEra.IsAvailable && pendingEra.Reason.Contains("PendingCultureConfirmation", StringComparison.Ordinal) &&
                   pendingEra.Reason.Contains("culture_transition", StringComparison.Ordinal),
                $"advance_era must be hidden while a culture defer is unresolved (got: {pendingEra.Reason}).");
            var confirmedEra = ActionAvailabilityEvaluator.EvaluateToolAvailability("advance_era", confirmedView);
            Assert(!confirmedEra.IsAvailable && confirmedEra.Reason.Contains("NextEraAlreadyConfirmed", StringComparison.Ordinal),
                "advance_era must stay hidden while the confirmed transition is applied at turn end.");
            var readyView = Batch2BaseView(0);
            readyView.Meta.BridgeVersion = "0.6.3";
            readyView.EraAndCulture.IsNextEraUnlocked = true;
            readyView.EraAndCulture.EraStarsEarned = 7;
            readyView.EraAndCulture.EraStarsRequired = 7;
            readyView.EraAndCulture.HasChosenNextFaction = false;
            readyView.EraAndCulture.NextFactionChoice = new NextFactionChoiceDto();
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("advance_era", readyView).IsAvailable,
                "advance_era must mount when the next Era is unlocked and nothing is pending.");
            var lockedView = Batch2BaseView(0);
            lockedView.Meta.BridgeVersion = "0.6.3";
            lockedView.EraAndCulture.IsNextEraUnlocked = false;
            var lockedEra = ActionAvailabilityEvaluator.EvaluateToolAvailability("advance_era", lockedView);
            Assert(!lockedEra.IsAvailable && lockedEra.Reason.StartsWith("NextEraLocked", StringComparison.Ordinal),
                "advance_era must be hidden before the Era-Star unlock with NextEraLocked.");

            // (e) The dynamic palette integrates those gates (mount/exclude map) without touching fixed tools.
            var spawnPalette = TurnToolCatalog.EvaluateDynamicPalette(spawnView, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            Assert(spawnPalette.ActiveToolNames.Contains("change_unit_spawn_position"),
                "EvaluateDynamicPalette must mount change_unit_spawn_position for the READY-alternative view.");
            var legacyPalette = TurnToolCatalog.EvaluateDynamicPalette(legacyView, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            Assert(!legacyPalette.ActiveToolNames.Contains("change_unit_spawn_position") &&
                   !legacyPalette.ActiveToolNames.Contains("culture_transition") &&
                   legacyPalette.ExcludedToolsWithReason["change_unit_spawn_position"].StartsWith("RequiresBridgeV063", StringComparison.Ordinal),
                "The dynamic palette must exclude the Batch 3 Zone B tools on an old Bridge with a concrete reason.");
            Assert(legacyPalette.ActiveToolNames.Contains("inspect_definition") && legacyPalette.ActiveToolNames.Contains("end_turn"),
                "Fixed Zone A tools must stay mounted regardless of Bridge version gating of Zone B tools.");
        });

        Run("164. Batch3 State-Diff Verification (Three-State): Spawn Moved / Culture Adopt-Confirm-Cancel Applied, No-Change Failure Echo with Live DTO Evidence, and Timeout PendingOrUnverified", () =>
        {
            var ok = new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" };

            // (a) Spawn move confirmed by the fresh slot/candidate snapshot => Applied.
            var spawnBefore = Batch3SpawnView();
            var spawnAfter = Batch3SpawnView();
            Batch3ApplySpawnMove(spawnAfter, toTile: 15 * Batch3WorldWidth + 22, column: 22);
            var spawnCmd = SimulationOrderToolHandler.TranslateToBridgeCommand("diff-spawn", "change_unit_spawn_position",
                Batch3Args(("cityId", "791"), ("spawnType", "Land"), ("x", "22"), ("y", "15")), spawnBefore).Cmd!;
            var (spawnOutcome, spawnFeedback) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                0, spawnCmd, ok, spawnBefore, spawnAfter);
            Assert(spawnOutcome == OrderOutcomeKind.Applied &&
                   spawnFeedback.Contains("moved to (22,15)", StringComparison.Ordinal) &&
                   spawnFeedback.Contains("persistent for future units", StringComparison.Ordinal),
                $"A confirmed spawn-slot change must be verified Applied with coordinates (outcome={spawnOutcome}, feedback={spawnFeedback}).");

            // (b) No diff => definitive failure with live evidence (never a fabricated success).
            var spawnUnchanged = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, spawnCmd, ok, spawnBefore, spawnBefore);
            Assert(spawnUnchanged.Outcome == OrderOutcomeKind.Failed &&
                   spawnUnchanged.Feedback.Contains("did NOT change to tile", StringComparison.Ordinal) &&
                   spawnUnchanged.Feedback.Contains("[LiveSpawn: City=`791`", StringComparison.Ordinal),
                "A spawn order without a state diff must be a definitive failure carrying the live spawn evidence.");
            var spawnTimeout = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, spawnCmd,
                new GameActionResultDto { Succeeded = false, OrderResponse = "Timeout" }, spawnBefore, spawnBefore);
            Assert(spawnTimeout.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   spawnTimeout.Feedback.Contains("PENDING [Timeout]", StringComparison.Ordinal),
                "A timed-out spawn order must stay PendingOrUnverified (Batch 1 three-state rule preserved).");

            // (c) adopt_culture: pending-unconfirmed after-view => Applied; unchanged => Failed with LiveCulture echo.
            var adoptBefore = Batch2BaseView(0);
            adoptBefore.Meta.BridgeVersion = "0.6.3";
            var adoptAfter = Batch3PendingCultureView(confirmed: false);
            var adoptCmd = SimulationOrderToolHandler.TranslateToBridgeCommand("diff-adopt", "advance_era",
                Batch3Args(("culture", "Culture_Era3_A"), ("defer", "true")), adoptBefore).Cmd!;
            var adoptOutcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, adoptCmd, ok, adoptBefore, adoptAfter);
            Assert(adoptOutcome.Outcome == OrderOutcomeKind.Applied &&
                   adoptOutcome.Feedback.Contains("unconfirmed", StringComparison.Ordinal) &&
                   adoptOutcome.Feedback.Contains("culture_transition(op=\"confirm\", target=\"Culture_Era3_A\")", StringComparison.Ordinal),
                $"A reserved-unconfirmed culture must verify Applied and point at culture_transition (feedback={adoptOutcome.Feedback}).");
            var adoptFailed = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, adoptCmd, ok, adoptBefore, adoptBefore);
            Assert(adoptFailed.Outcome == OrderOutcomeKind.Failed &&
                   adoptFailed.Feedback.Contains("did not take effect", StringComparison.Ordinal) &&
                   adoptFailed.Feedback.Contains("[LiveCulture: HasChosenNextFaction=", StringComparison.Ordinal),
                "An adopt without a pending-choice diff must be a definitive failure with the live culture echo.");

            // (d) confirm: chosen+confirmed after-view => Applied; otherwise Failed.
            var confirmCmd = SimulationOrderToolHandler.TranslateToBridgeCommand("diff-confirm", "culture_transition",
                Batch3Args(("op", "confirm"),("target","Culture_Era3_A")), adoptAfter).Cmd!;
            var confirmApplied = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, confirmCmd, ok,
                adoptAfter, Batch3PendingCultureView(confirmed: true));
            Assert(confirmApplied.Outcome == OrderOutcomeKind.Applied &&
                   confirmApplied.Feedback.Contains("CONFIRMED", StringComparison.Ordinal) &&
                   confirmApplied.Feedback.Contains("irreversible", StringComparison.Ordinal),
                "A confirmed transition must verify Applied and state the irreversible window.");
            var confirmFailed = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, confirmCmd, ok, adoptBefore, adoptBefore);
            Assert(confirmFailed.Outcome == OrderOutcomeKind.Failed, "A confirm without a confirmed after-state must be a definitive failure.");

            // (e) cancel: pending -> cleared => Applied; cleared after a non-pending before => Failed (no fabricated Applied).
            var clearedAfter = Batch2BaseView(0);
            clearedAfter.Meta.BridgeVersion = "0.6.3";
            var cancelCmd = SimulationOrderToolHandler.TranslateToBridgeCommand("diff-cancel", "culture_transition",
                Batch3Args(("op", "cancel"),("target","Culture_Era3_A")), adoptAfter).Cmd!;
            var cancelApplied = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cancelCmd, ok, adoptAfter, clearedAfter);
            Assert(cancelApplied.Outcome == OrderOutcomeKind.Applied &&
                   cancelApplied.Feedback.Contains("CANCELLED", StringComparison.Ordinal) &&
                   cancelApplied.Feedback.Contains("released", StringComparison.Ordinal),
                "A cancelled pending choice must verify Applied and explain the culture release.");
            var cancelStale = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cancelCmd, ok, clearedAfter, clearedAfter);
            Assert(cancelStale.Outcome == OrderOutcomeKind.Failed &&
                   cancelStale.Feedback.Contains("pre-order snapshot", StringComparison.Ordinal),
                "A cancel on a pre-order snapshot with no pending choice must not claim Applied.");
            var cultureTimeout = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, confirmCmd,
                new GameActionResultDto { Succeeded = false, OrderResponse = "Timeout" }, adoptAfter, adoptAfter);
            Assert(cultureTimeout.Outcome == OrderOutcomeKind.PendingOrUnverified,
                "A timed-out culture transition must stay PendingOrUnverified.");
        });

        Run("165. Batch3 Culture Hard Lock & Panels: Pending-Unconfirmed end_turn Hard Lock (Formal Gate + Wake-Up + Player Reply), Post-Confirm Release, Spawn-Slot/Culture Panel Rendering & Foreign-Data Boundary", () =>
        {
            // (a) The pending-unconfirmed choice is a HARD engine lock: [L2.1] item + formal end_turn gate block.
            var pendingView = Batch3PendingCultureView(confirmed: false);
            var mandatoryItems = MandatoryDecisionService.EvaluateAll(pendingView);
            Assert(mandatoryItems.Any(i => i.Category == MandatoryDecisionService.CultureConfirmationCategory && i.IsHardEngineLock),
                "EvaluateAll must emit a HARD LOCK CultureConfirmation item while a next-Era choice is pending-unconfirmed.");
            var cultureItem = MandatoryDecisionService.TryBuildCultureConfirmationItem(pendingView);
            Assert(cultureItem != null && cultureItem.IsHardEngineLock && cultureItem.Category == MandatoryDecisionService.CultureConfirmationCategory &&
                   cultureItem.DetailedGatePrompt.Contains("culture_transition(op=\"confirm\", target=\"Culture_Era3_A\")", StringComparison.Ordinal) &&
                   cultureItem.DetailedGatePrompt.Contains("culture_transition(op=\"cancel\", target=\"Culture_Era3_A\")", StringComparison.Ordinal) &&
                   cultureItem.DetailedGatePrompt.Contains("Culture_Era3_A", StringComparison.Ordinal),
                "The hard-lock item must name the pending culture and both resolution calls.");
            var gate = MandatoryDecisionService.EvaluateEndTurnGate(pendingView, currentRound: 99, turnSummary: "test");
            Assert(!gate.AllowedToEndTurn && gate.BlockingItems.Any(i => i.Category == MandatoryDecisionService.CultureConfirmationCategory) &&
                   gate.FeedbackMessage.Contains("culture_transition", StringComparison.Ordinal),
                "end_turn must stay HARD-LOCKED past the soft-gate degrade round while a pending culture choice is unresolved.");
            Assert(MandatoryDecisionService.EvaluateSameTurnWakeUpItems(pendingView)
                       .Any(i => i.Category == MandatoryDecisionService.CultureConfirmationCategory),
                "The same-turn wake-up path must schedule the CultureConfirmation hard lock.");
            Assert(!MandatoryDecisionService.EvaluateEndTurnGate(pendingView, 100, "pending", ignoreSoftGates: true).AllowedToEndTurn,
                "A pending culture requires the player even during the final reply.");
            Assert(MandatoryDecisionService.HasUnresolvedHardEngineLocks(pendingView),
                "HasUnresolvedHardEngineLocks must report the pending culture choice.");

            // (b) Confirmed / no-pending views must NOT keep the lock (the era flips at turn end).
            Assert(MandatoryDecisionService.TryBuildCultureConfirmationItem(Batch3PendingCultureView(confirmed: true)) == null,
                "A confirmed choice must not emit the pending-confirmation hard lock.");
            var noPendingView = Batch2BaseView(0);
            noPendingView.Meta.BridgeVersion = "0.6.3";
            Assert(MandatoryDecisionService.TryBuildCultureConfirmationItem(noPendingView) == null,
                "No chosen culture must not emit the hard lock.");
            Assert(MandatoryDecisionService.EvaluateEndTurnGate(noPendingView, currentRound: 99, turnSummary: "test").AllowedToEndTurn,
                "A view without hard locks must allow end_turn.");
            // Legacy fallback: old snapshots may only carry HasChosenNextFaction/IsNextFactionConfirmed.
            var legacyPending = Batch2BaseView(0);
            legacyPending.Meta.BridgeVersion = "0.6.3";
            legacyPending.EraAndCulture.HasChosenNextFaction = true;
            legacyPending.EraAndCulture.IsNextFactionConfirmed = false;
            legacyPending.EraAndCulture.NextFactionName = "Culture_Era3_Legacy";
            legacyPending.EraAndCulture.NextFactionChoice = new NextFactionChoiceDto();
            Assert(MandatoryDecisionService.TryBuildCultureConfirmationItem(legacyPending) != null,
                "The legacy HasChosenNextFaction=false/IsNextFactionConfirmed pair must still drive the hard lock when the DTO was not extracted.");

            // (c) cities panel renders the viewer-own spawn slots + READY/SELECTED candidates; cultures panel renders pending/confirmed.
            var spawnView = Batch3SpawnView();
            string citiesPanel = EnginePanelInspector.InspectPanel(spawnView, "cities", null);
            Batch2AssertContains(citiesPanel, "Unit Spawn Slots (current persistent spawn point per type", "cities panel must render the current spawn slots");
            Batch2AssertContains(citiesPanel, "`Land`:", "cities panel must name the spawn slot type");
            Batch2AssertContains(citiesPanel, "Selected=`True`", "cities panel must echo the selected spawn slot boolean");
            Batch2AssertContains(citiesPanel, "CanSelectNow=`True`", "cities panel must echo the READY spawn slot boolean");
            Batch2AssertContains(citiesPanel, "change_unit_spawn_position(cityId=791", "cities panel must surface the exact legal call shape when an alternative READY pin exists");
            Batch2AssertContains(citiesPanel, "Unit Spawn Points", "cities panel must keep the legacy candidate pin line");
            Batch2AssertContains(citiesPanel, "[SELECTED]", "candidate pin line must mark the currently selected pin");
            Batch2AssertContains(citiesPanel, "[READY]", "candidate pin line must mark selectable alternative pins");
            string pendingCities = EnginePanelInspector.InspectPanel(pendingView, "cities", null);
            Batch2AssertContains(pendingCities, "PENDING CONFIRMATION", "cities panel must warn about the pending culture confirmation");
            Batch2AssertContains(pendingCities, "culture_transition(op=\"confirm\", target=\"Culture_Era3_A\")", "cities panel must name the resolution call");
            string pendingCultures = EnginePanelInspector.InspectPanel(pendingView, "cultures", null);
            Batch2AssertContains(pendingCultures, "Next-Era Culture Choice — PENDING CONFIRMATION", "cultures panel must render the pending state machine");
            Batch2AssertContains(pendingCultures, "IsChosen=`true`, IsConfirmed=`false`", "cultures panel must echo the chosen/confirmed booleans");
            Batch2AssertContains(pendingCultures, "CanConfirm=`True`", "cultures panel must echo CanConfirm when extracted");
            Batch2AssertContains(pendingCultures, "CanCancel=`True`", "cultures panel must echo CanCancel when extracted");
            string confirmedCultures = EnginePanelInspector.InspectPanel(Batch3PendingCultureView(confirmed: true), "cultures", null);
            Batch2AssertContains(confirmedCultures, "Next-Era Culture Choice — CONFIRMED (effective at Turn End)", "cultures panel must render the confirmed state");
            Batch2AssertNotContains(confirmedCultures, "PENDING CONFIRMATION", "a confirmed choice must not render the pending banner");

            // (d) Foreign-data boundary: spawn slots are viewer-own data; a foreign settlement's slot list is never rendered
            //     for the viewer (DTO-level guard: only own settlements carry UnitSpawnSlots, and the panel reads the
            //     list it was given - the Bridge extractor populates it for own settlements only, see Batch3HygieneTests).
            var foreignCityView = Batch3SpawnView();
            foreignCityView.Settlements[0].UnitSpawnSlots = new List<UnitSpawnSlotDto>();
            foreignCityView.Settlements[0].AvailableSpawns = new List<AvailableSpawnDto>();
            string foreignPanel = EnginePanelInspector.InspectPanel(foreignCityView, "cities", null);
            Batch2AssertNotContains(foreignPanel, "Unit Spawn Slots (current persistent spawn point per type",
                "a snapshot without own spawn facts must not fabricate spawn-slot rows.");
        });
    }

    // =============================================================================================
    // Batch 3 spawn/culture fixtures (viewer-own DTOs only; deterministic, no engine calls)
    // =============================================================================================

    /// <summary>Viewer-own City (GUID 791) with a READY Land spawn slot + one alternative READY candidate pin.</summary>
    private static EmpireCompleteHumanView Batch3SpawnView()
    {
        var view = Batch2BaseView(0);
        view.Meta.BridgeVersion = "0.6.3";
        Batch3SeedSpawnCity(view);
        return view;
    }

    private static void Batch3SeedSpawnCity(EmpireCompleteHumanView view)
    {
        var city = view.Settlements[0];
        city.Status = "City";
        city.UnitSpawnSlots = new List<UnitSpawnSlotDto>
        {
            new()
            {
                UnitSpawnType = UnitSpawnTypeNames.Land,
                HasSpawnPoint = true,
                TileIndex = 15 * Batch3WorldWidth + 20,
                Column = 20,
                Row = 15,
                IsSelected = true,
                CanSelectNow = true,
                IsValidForSelection = true,
                HasAvailableUnitToBuild = true
            }
        };
        city.AvailableSpawns = new List<AvailableSpawnDto>
        {
            new()
            {
                TileIndex = 15 * Batch3WorldWidth + 20,
                Column = 20,
                Row = 15,
                UnitSpawnType = UnitSpawnTypeNames.Land,
                FailureFlags = "None",
                IsSelected = true,
                CanSelectNow = true
            },
            new()
            {
                TileIndex = 15 * Batch3WorldWidth + 22,
                Column = 22,
                Row = 15,
                UnitSpawnType = UnitSpawnTypeNames.Land,
                FailureFlags = "None",
                IsSelected = false,
                CanSelectNow = true
            }
        };
    }

    /// <summary>Applies a spawn-slot move to the after-view (tile is the new persistent spawn point).</summary>
    private static void Batch3ApplySpawnMove(EmpireCompleteHumanView view, int toTile, int column)
    {
        var city = view.Settlements[0];
        var slot = city.UnitSpawnSlots.First(s => s.UnitSpawnType == UnitSpawnTypeNames.Land);
        slot.TileIndex = toTile;
        slot.Column = column;
        slot.Row = 15;
        slot.IsSelected = true;
        foreach (var pin in city.AvailableSpawns)
            pin.IsSelected = pin.TileIndex == toTile;
    }

    /// <summary>Viewer-own pending next-Era culture choice (chosen, confirmed flag per parameter).</summary>
    private static EmpireCompleteHumanView Batch3PendingCultureView(bool confirmed)
    {
        var view = Batch2BaseView(0);
        view.Meta.BridgeVersion = "0.6.3";
        Batch3SeedPendingCulture(view, confirmed);
        return view;
    }

    private static void Batch3SeedPendingCulture(EmpireCompleteHumanView view, bool confirmed)
    {
        var era = view.EraAndCulture;
        era.IsNextEraUnlocked = true;
        era.EraStarsEarned = 7;
        era.EraStarsRequired = 7;
        era.HasChosenNextFaction = true;
        era.IsNextFactionConfirmed = confirmed;
        era.NextFactionName = "Culture_Era3_A";
        era.NextFactionChoice = new NextFactionChoiceDto
        {
            NextFactionName = "Culture_Era3_A",
            NextFactionDisplayName = "Culture A",
            IsChosen = true,
            IsConfirmed = confirmed,
            CanConfirm = !confirmed,
            CanCancel = !confirmed,
            PendingSinceTurn = -1
        };
    }

    private static GameActionCommandDto Batch3CultureCommand(string actionType, params (string Key, string Value)[] parameters)
    {
        var p = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in parameters) p[key] = value;
        return new GameActionCommandDto { ActionId = "batch3-culture", ActionType = actionType, Parameters = p };
    }

    private static Dictionary<string, string> Batch3Args(params (string Key, string Value)[] pairs)
    {
        var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in pairs)
            args[key] = value;
        return args;
    }
}
