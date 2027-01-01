using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>Compact [L1] charter digest used when <c>PromptVerbosity.CompactL1</c> is active
/// (applied symmetrically across all seats at high compaction guard levels), with an on-demand
/// pointer to the full <c>00_core_rules_charter</c> manual.</summary>
public static partial class TurnPromptAssembler
{
    private const string L1DigestText = """
# [L1] HUMANKIND Deterministic Mechanics Reference
> Common reference for all seats. Play from your own observations. Current game values take priority over examples. Use `view_panel(tab="rules")` for enabled settings and limits. A missing value is unknown. Use `send_feedback` to report unclear readings or actions.

## [L1.1] Victory and end conditions
Only first place wins. Check Fame, rank, the enabled end conditions and current progress in [L2.3]. EndGameApproaching is a warning while NotEnded. LastTurn marks the final turn. Elimination can follow the loss of all settlements and units. Use the recorded countdown. A game's turn limit and an experiment's observation period can differ.

## [L1.2] Eras and cultures
Neolithic targets scale with GameSpeed. Read `cultures` for the current star requirement, progress, rewards, catch-up and available choices. Later targets can depend on the era-entry baseline. Earnings displayed with the fame bonus already include that bonus. `advance_era` uses a listed culture or a legal transcendence. `defer=true` leaves a choice for `culture_transition`. A confirmed selection takes effect at turn end. Check `events` for mandatory decisions.

## [L1.3] Movement and battles
Use absolute (x,y). East-west wrap depends on WorldWrap. Use `map_atlas` for known territories, `map_hex` for visible details, `map_pins` for features, `map_city` for city placement, and `map_route` to inspect movement. Unexplored cells are omitted. Fog can hide current units and affect path costs. Check remaining MP and per-hull sea restrictions after movement.
Use a single `battle:<id>` prefix per military targetId. Check :roster, :targets, :terrain and :support. Complete selectors are `battle:<id>:unit:<actor>` for movement, `battle:<id>:unit:<actor>:around` for highlights and `battle:<id>:unit:<actor>:<x>:<y>` for one cell. Wait during the other side's input phase. Recheck after each action. A missing contact alone does not confirm destruction.

## [L1.4] Outposts and cities
Camp cost scales live with owned territories/Cities and distance. Before direct `found_outpost`, check `actions:army:<armyId>` for a camp quote here. A separate `move_army` may stop short. Verify the camp in `cities` > `outposts`. Check upgrade or attachment fees, city stability, the city cap and over-cap Influence upkeep.

## [L1.5] Production and research
Only one queued construction can occupy a hex. `city_queue` always needs cityId. `add` appends item or items. `top` prepends one. `research_queue` uses tech or techs. `move` uses from and to, `remove` uses index. Batches stop on rejection or uncertainty. Recheck current zero-based indices.
Use `start_shared` with item and x,y to place a shared project. Check the new queue before `shared` with the exact ParticipationDefinitionName and no coordinates.
`view_panel(tab="cities",targetId="<cityId>:placements")` checks current visible sites. Use `map_city` for replacements, worker effects and borough extension. Prices can change. Use `city_buyout` for the queue head or set `available=true` for an eligible catalog item. Use a currency offered on that row. Recheck `<cityId>:buyout`. Requirements show current access, minimum and optimal levels. Examine `trade` for paid and delivered amounts.

## [L1.6] Diplomacy, society and turn control
Use `diplomacy` for known partners, war support, obligations, valid demands and peace terms. A private draft still needs a valid submission. Check accepted terms or an actual relation change before treating a war as over. Use `civics`, `religion` and `research` for available choices. Use `save_notes` for your own notebook.
Tool availability changes during a turn. Independent reads can run together. Orders run in call order. Inspect the actual target before retrying an unconfirmed order. `end_turn` checks mandatory choices. Empty queues are optional. A later reply may be required in the same turn. Use the same selection and the indicated page to continue a long response.
""";

    /// <summary>Renders the compact [L1] layer (digest + on-demand charter pointer), hard-capped at L1DigestMaxChars.</summary>
    internal static string BuildLayer1Digest()
    {
        const int pointerReserve = 440;
        var sb = new StringBuilder(6144);
        sb.AppendLine("<!-- LAYER 1: DETERMINISTIC MECHANICS REFERENCE (COMPACT DIGEST) -->");
        int digestBudget = Math.Max(1_000, PromptBudget.L1DigestMaxChars - sb.Length - pointerReserve);
        string digest = L1DigestText.Trim();
        if (digest.Length > digestBudget)
            digest = TruncateAtLineBoundary(digest, digestBudget);
        sb.AppendLine(digest);
        sb.AppendLine();
        sb.AppendLine("- **Full rulebook (on demand)**: call `read_manual(topic=\"00_core_rules_charter\")` for the full rules chapter; `read_manual(topic=\"01\"..\"06\")` covers era/settlement/military/diplomacy/society/tools chapters. `view_panel(tab=\"notes\")` prints the full `[L4]` notebook (every pinned milestone + chronicle entry).");
        string result = sb.ToString().TrimEnd();
        if (result.Length > PromptBudget.L1DigestMaxChars)
            result = TruncateAtLineBoundary(result, PromptBudget.L1DigestMaxChars);
        return result;
    }

    private static string TruncateAtLineBoundary(string text, int maxChars)
    {
        if (text.Length <= maxChars) return text;
        int cut = maxChars;
        while (cut > 0 && text[cut - 1] != '\n') cut--;
        if (cut <= 0) cut = maxChars;
        return text[..cut].TrimEnd() + "\n- *[digest truncated — read_manual(\"00_core_rules_charter\") for the full charter]*";
    }
}
