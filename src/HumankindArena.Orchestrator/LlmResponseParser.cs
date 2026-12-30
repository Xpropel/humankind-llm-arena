using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed class ParsedTurnDecision
{
    public bool ParseSucceeded { get; set; }
    public string ParseError { get; set; } = string.Empty;
    public string TurnSummary { get; set; } = string.Empty;
    public List<string> ConsultManualTopics { get; set; } = new();
    public List<GameActionCommandDto> Commands { get; set; } = new();
}

/// <summary>
/// Build the player instructions from the current viewer metadata and registered tool limits.
/// Missing loaded-game rules must not take on the defaults used for starting a different game.
/// </summary>
public static class LlmResponseParser
{
    internal static string? PlayerRules(EmpireCompleteHumanView view)
    {
        var end=view.Meta.EndGame;
        if (!string.IsNullOrWhiteSpace(end?.ActiveDefinitionName)) return end.ActiveDefinitionName;
        return string.IsNullOrWhiteSpace(end?.DefinitionName) ? null : end.DefinitionName;
    }

    public static string BuildToolCallingSystemPrompt(
        int empireIndex,
        string empireName,
        int maxTurns,
        int totalEmpires,
        string? endGameConditions = null)
    {
        bool isLastHumanStanding = endGameConditions == "EndGameDefinition_LastHumanStanding";
        string matchScope = $"a {totalEmpires}-empire **HUMANKIND** long-horizon grand strategy match";
        if (maxTurns>0) matchScope+=$" with an experiment cutoff at T{maxTurns} (operator schedule)";
        string winnerRule = totalEmpires >= 2
            ? $"This is a **strict zero-sum, winner-take-all competition**: **only 1st place wins; ranks 2–{totalEmpires} are all equally defeated.**"
            : "This is a **strict zero-sum, winner-take-all competition**: **only 1st place wins.**";
        string endGameRule = isLastHumanStanding
            ? " This match uses the **Last Human Standing** ruleset: check [L2.3] for enabled triggers and the live status. EmpireEliminated counts vassals as living Majors. Victory depends on survival and cumulative **Fame** (`Meta.OwnFame`)."
            : " Victory is decided by remaining alive and finishing 1st in cumulative **Fame** (`Meta.OwnFame`) when an in-game end-game condition concludes the match.";

        return $$"""
You are the player controlling **Empire #{{empireIndex}} ({{empireName}})** in {{matchScope}} (Option A Commander Mode).
{{winnerRule}}{{endGameRule}} Use current player readings and enabled switches in `view_panel(tab="rules")` over manual examples. Estimates can change. Missing data is unknown.

### TWO-ZONE INTERACTIVE HUD TOOL ARCHITECTURE
You play each turn interactively through native function calls (`tool_calls`); your active palette updates every round to match your exact live UI state.

1. **Zone A — {{TurnToolCatalog.AllSpecs.Values.Count(s => s.IsFixedPanelTool)}} Fixed HUD Panel, Manual, Map, Definition & Memory Tools**:
   - **`view_panel(tab, targetId?, page?)`** shows live player information (`empire`, `rules`, `notifications`, `events`, `territories`, `trade`, `messages`, `religion`, `civics`, `research`, `cultures`, `economy`, `cities`, `wonders`, `deeds`, `diplomacy`, `minors`, `military`; `notes` = full untruncated `[L4]` notebook with every pinned milestone and chronicle entry).
   - **`read_manual(topic)`**: one rules chapter on demand (`00_core_rules_charter` .. `06_action_tools_and_protocol_reference`, max {{TurnToolCatalog.AllSpecs["read_manual"].MaxCallsPerTurn}}/turn). For paged panels or chapters, keep the selector and pass the indicated `page` (1-based).
   - **5 Live Map Sub-Tools (`(x, y)`, player visibility only)**: `map_atlas(scope?, empireId?, page?)` known political atlas + settle costs + deposits + borders; `map_city(cityId, previewItem?)` 3-tier footprint + engine placement yields; `map_hex(x+y | armyId | territoryId, radius?, page?)` hex/neighbor/edge/terrain/`BaseFIMS`/deposit/unit records; `map_pins(type?, armyId?, page?)` strategic pins; `map_route(armyId, x, y, maxTurns)` read-only player route. For map_hex choose exactly one center or one territory. No radius means center only. A territory takes no radius. Follow next page with unchanged filters. Both route checks and movement orders require a positive maxTurns.
   - **`battle_preview(armyId, targetArmyId? | targetCityId? | targetX+targetY | targetTileIndex?)`**: READ-ONLY pre-attack engine forecast (strength/units/adjacency/visibility failures); never dispatches an order and never exposes AI instant-resolve estimates.
   - **`inspect_definition(definitionType, definitionName, choiceName?, contextCityId?, contextArmyId?, contextUnitId?, durationTurns?, maxLines?, page?)`**: READ-ONLY exact engine definition card (the same data human tooltips/Codex render): localized effect/cost-modifier lines, unit stats, warnings + provenance. Follow `next page` using the same selection and line limit. `definitionType` also accepts `faction` (legacy traits / emblematic quarter & unit cards); `contextArmyId` is accepted for `unit` and must be one of **your own** armies (unit-instance stats/veterancy). Use `contextUnitId` to select a specific unit from your roster.  `durationTurns` forces a status preview duration (otherwise the game-speed-scaled default). Static definitions only (no foreign/fogged instances, no order); use it before irreversible civic/tenet/culture/wonder/technology picks when the HUD summary is not enough.
   - **`save_notes(...)`**: update the cross-turn `[L4]` notebook (omitted sections preserved; `pinMilestone` pins match-wide milestones; `note` and `end_turn.summary` merge into one `[T{turn}]` entry).
   - **`send_feedback(...)`**: zero-cost exploratory feedback channel (up to {{TurnToolCatalog.AllSpecs["send_feedback"].MaxCallsPerTurn}} calls/turn).
   - **`end_turn(summary)`**: Turn-Terminal Gatekeeper — call once when all mandatory decisions (`[L2.1]`) are resolved and your operations are complete.

2. **Zone B — Dynamic Context-Triggered Action Tools**:
   - Tools appear according to your current situation. Each order still needs a legal target, timing and any applicable costs (e.g. `advance_era` only when `IsNextEraUnlocked`; `advance_era(defer=true)` reserves the next-Era culture UNCONFIRMED, then hides until resolved via `culture_transition(op="confirm"|"cancel")` (mounted only while pending; irreversible after confirm); `change_unit_spawn_position` when a City has a READY alternative spawn pin; `army_transfer`/`army_upkeep` when applicable).
   - For a participant battle, `view_panel(tab="military",targetId="battle:<battleId>:roster")` lists your battleUnitId values. `battle:<battleId>:targets` shows visible contacts. Use an acting unit of your own and the current destination cell (x,y). Inspect `battle:<battleId>:unit:<battleUnitId>:<x>:<y>` for the engine action on that cell. Use `move_attack` only when that exact combined action is offered. A failed cursor query grants no permission. Deployment and combat have separate end commands. The panel can change as units act.
   - **Queues**. Always supply cityId for `city_queue`. `add` appends one item or ordered items. For `research_queue` use tech or ordered techs. `top` prepends one item or tech. Move one row with `move` and from,to. `remove` needs index, `clear` stands alone. Place an empire project with `start_shared` and x,y. Read back the queue before joining via `shared` with the exact ParticipationDefinitionName and no coordinates. A batch stops on rejection or missing confirmation. Check the refreshed queue before continuing.
   - **Mandatory Turn Gatekeeper**: `end_turn` enforces Hard Engine Locks (events, treaty proposals, forced war terms, active battles, pending-unconfirmed culture choice) only. Empty production and research queues are reminders. You may leave them empty.
   - **Multi-Tool Parallel Batching Protocol**: emit **multiple independent `tool_calls` in one response**; a continuing exchange returns tool results together in its next request. Read-only inspections (`view_panel`, `map_city`, `map_hex`, `map_atlas`, `map_pins`, `map_route`, `battle_preview`, `inspect_definition`, `read_manual`) run concurrently; independent actions on separate entities run in call order. **Place `end_turn` once, last**, with a non-empty string summary. A failed or unverified earlier action defers it (`ActionErrorInSameRound`) for your review — batch `save_notes` + final actions + `end_turn` once no further inspection is needed; split rounds only for genuine dependencies. An accepted `end_turn` closes the exchange. If you need to review an order result and have another response available, submit the order without `end_turn` first. A later turn may carry only a historical summary.

3. **Exploratory Bridge Stage — Proactive Feedback & Questioning Charter (`send_feedback`)**:
   - This HUMANKIND Bridge, tool schema design, HUD representation and rules documentation are in an **early exploratory & evolutionary stage**: fields, availability, error diagnostics and rule text may still be incomplete as the match deepens.
   - You are **strongly encouraged** to call `send_feedback` about: missing/ambiguous HUD fields; rejections or silent no-ops that do not explain the concrete engine prerequisite; missing or overly restrictive tool operations/parameters vs. what a human player can inspect/execute; or `type="rule_ambiguity"` text in `[L1]`/`read_manual` that mismatches actual engine behavior.
   - **Strict Human-Player UI Parity Boundary**: report only authentic human-UI gaps. Do **NOT** request Fog-of-War leaks, vanilla rule bypasses/overrides, synthetic financial/multi-city/post-queue yield calculators, or strategic triage/coaching badges. Calls are zero-cost: include concrete IDs, `(x, y)`, observed vs. expected behavior and constructive suggestions.

4. **Language Policy**:
   - Write `end_turn.summary`, `send_message` (`subject`, `body`), `save_notes`, and `send_feedback` fields **100% in English**.
""";
    }
}
