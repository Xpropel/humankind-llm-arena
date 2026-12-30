using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Batch 3 (P1): Zone A read-only definition-effect inspection tool (<c>inspect_definition</c>).
///
/// This is the 12th fixed Zone A tool. Its JSON schema is deliberately STATIC (no per-empire dynamic
/// enum / defaults) so all four LLM empires receive a byte-identical definition: the
/// <c>definitionType</c> enum is the shared <see cref="DefinitionInspectionCodes.SupportedDefinitionTypes"/>
/// list and every context parameter is optional. Viewer gating, cache provenance, fail-closed reasons and
/// output caps are all enforced by the Bridge endpoint / formatter, never by a per-state schema mutation.
/// The tool never issues an order and cannot inspect foreign or fogged INSTANCES - only static definition
/// data (the same knowledge the human UI renders in its tooltips / Codex).
/// </summary>
public static partial class TurnToolCatalog
{
    private static void AddInspectionDefinitionTools(List<ToolSpec> list)
    {
        list.Add(Make(
            "inspect_definition",
            isFixed: true,
            ToolCardinalityKind.ReadOnlyInspection,
            maxCalls: 12,
            "",
            "",
            "Read-only exact engine definition card (constructibles, techs, civics, tenets, units, statuses, wonders, resources, factions/traits, ideologies, diplomacy, terrains, grievances, eras, pollution). Returns localized effects, cost modifiers, game-speed durations, stats & requirements. Does NOT issue orders. Static effects or supported own-instance context. A card does not certify local eligibility. Curiosity rewards hidden.",
            new()
            {
                ["definitionType"] = PropEnum("string",
                    "Use only listed types. unitAbility expects an engine unit ability ID. For use_affinity action keys read view_panel(tab=\"cultures\"). For tenet, use a row ID under All Religious Tenets in view_panel(tab=\"religion\"). For LegacyTrait_ IDs use factionTrait. For a whole civilization use faction. For districts, infrastructure and Extension_ArtificialWonder_ IDs use constructible. For naturalWonder use NaturalWonder_ IDs only. Read NaturalSite labels in map_hex.",
                    DefinitionInspectionCodes.SupportedDefinitionTypes.ToArray()),
                ["definitionName"] = Prop("string", "Exact DefinitionName. For construction IDs check cities <cityId>:catalog. For unit copy full DefinitionName from your roster or cities <cityId>:units. Never infer from battle labels, era or numbers. For current Fame star progress use cultures:stars. Use era for exact Fame_EraStar_ rows, BaseRpn or level keys under Era Stars in rules/eras_stars. Skip Catch-Up and ThresholdRpn. For naturalWonder use the NaturalWonder_ ID printed on map_hex or map_pins. NaturalSite and POI_ labels describe map tiles. Read their terrain and BaseFIMS via map_hex."),
                ["choiceName"] = Prop("string", "Optional selector for civic/ideology/diplomaticAbility/agreement. For agreement use definitionName=category and choiceName=level from the proposal. A category alone can inspect a unique incoming signing preview."),
                ["contextCityId"] = Prop("string", "Optional own settlement GUID, supported ONLY for definitionType='constructible'. Check menu failures and placement separately."),
                ["contextTileIndex"] = Prop("integer", "UNSUPPORTED for all definitionTypes in v1 (use map_city)."),
                ["contextArmyId"] = Prop("string", "Optional for a current own unit of the requested type. For an upgrade target's base card omit both contextArmyId and contextUnitId."),
                ["contextUnitId"] = Prop("string", "Current own unit GUID matching definitionName. For an upgrade card omit contextUnitId and contextArmyId."),
                ["durationTurns"] = Prop("integer", "Status preview turns (omit for game-speed default)."),
                ["maxLines"] = Prop("integer", "1-500 lines/page"),
                ["page"] = Prop("integer", "1-based. Use next page=N.")
            },
            required: new[] { "definitionType", "definitionName" }));
    }
}
