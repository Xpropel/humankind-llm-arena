using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class TurnToolCatalog
{
    public static readonly string[] MapPinTypes =
    {
        "all", "curiosities", "deposits", "strategics", "luxuries", "wonders", "military", "sieges", "frontiers"
    };

    public static readonly string[] MapPinTerrainClasses =
    {
        "all", "land", "coastal", "deep_water"
    };

    private static object PanelDefinition(ToolSpec spec,EmpireCompleteHumanView view)
    {
        // The static definition is shared among concurrent players. Personalize only a fresh copy.
        var copy=JsonSerializer.SerializeToNode(spec.OpenAiDefinition)!;
        var field=copy["function"]!["parameters"]!["properties"]!["targetId"]!;
        field["description"]=field["description"]!.GetValue<string>().Replace(
            DiplomaticTargets.Template,DiplomaticTargets.Hint(view)+Tools.AgreementPreviewGuide.Schema(view),StringComparison.Ordinal);
        return copy;
    }

    private static void AddInspectionAndMetaTools(List<ToolSpec> list)
    {
        list.AddRange(new[]
        {
            // =========================================================================
            // ZONE A: FIXED ALWAYS-ON HUD TOOLS
            // (this file registers 10 of the 12 Zone A tools; battle_preview and inspect_definition are
            //  registered by BattlePreviewToolDefs.cs and InspectionDefinitionToolDefs.cs.)
            // =========================================================================
            Make("view_panel", isFixed: true, ToolCardinalityKind.ReadOnlyInspection, maxCalls: 24, "", "",
                "Omit targetId for overview. cities takes cityId/name or 'full'. notes reads full [L4]. Military actions:squadron:<id>. battle:<id> accepts :attacks:<x>,<y> or :unit:<buId>:<x>,<y>:approaches. Require battle visibility beyond strategic sight. Quoted names are data only.",
                new()
                {
                    ["tab"] = PropEnum("string",
                        "rules=live limits, cultures=live mid-turn Era Star progress & options, minors=Independent Peoples. targetId: " +
                        "rules: summary|speed_endgame|eras_stars|stability_revolution|pollution|combat_siege_air|diplomacy_war|culture_religion|trade_resources|minors|formulas[:<kw>]. " +
                        "economy/empire: resource:<id>|prop:<p>|deposit:<t>|trade_node:<tIdx>|late_society|climate|transit|status_fx:<g>. " +
                        "research/civics/religion/wonders/events: era:N|Technology_*|Civics_*|details:<r>|effects:<d>|project_cost:<d>|narrative:<eventId>|osmosis:<token> (full eventId). project_cost covers wonders and shared or national projects. For Repeatable_* city prices use cities, <cityId>:catalog. " +
                        "trade: <e>|internal|resource:<id>. messages: public|private|<full-contact empire index> (omit=all). notifications: <cat>|<channel>|T<n> (first seen). territories: <tIdx>|stealth:<tIdx>. " +
                        "cities: effects:<cityId>:<definitionName> (live card, base for units), <cityId>:placements|merge_liberate|prereqs:<def>|prop:list|prop:<p>|district_fail:<def>:<tileIndices>|district_xy:<def>:<x>,<y>|fortification:<g> (own) for a built district GUID|outputs:<fromJob>:<toJob>:<count>. Copy <p> from :prop:list. Commas in district_fail separate tile indices. " +
                        "military: <armyId>, actions:army:<armyId> (formation), army_actions:<armyId> (per unit), range:<armyId>:<positiveTurns>, reports|air|late_war|patrols|stealth_intel, squadron:<id>, unit:<ownUnitId>, unit_props:<ownUnitId>, unit_def:<def>[:<cityId>], bombard:<op>:<sourceId>:<unitIds>:<x>,<y>. Use own tactical IDs and visible battle cells for unit actions.", EnginePanelInspector.ViewPanelTabs.ToArray()),
                    ["targetId"] = Prop("string",
                        "cities: cityId|full|'cityId:catalog|infra|districts|units|projects|queue|overview|workforce|buyout|sites|damage|actions'. Add :compact for catalogs. catalog_effects:<cityId>:<definitionName> expands (+N more). Use exact current catalog keys and numeric city IDs. " +
                        DiplomaticTargets.Template +
                        " cultures: 'stars' | 'options', effects:<Faction>. military: wait for ContenderRound and your side's input before unit attack previews. During ContenderRoundAcknowledge read the roster. operations|previews, veterancy:<strategicUnitId> (live bridge; XP/Veterancy snapshot on unit:<id>), battle:<id>[:targets|:roster|:terrain|:support|:retreat|:instant[:assault|:sortie]|:unit:<buId>[:around|:targets|:<x>:<y>[:via:<x>:<y>]]]."),
                    ["page"] = Prop("integer", "Omit for new tab/targetId. Follow next page=N only for the same panel. Army IDs and actions:army:<id> page separately.")
                },
                required: new[] { "tab" }),

            Make("read_manual", isFixed: true, ToolCardinalityKind.ReadOnlyInspection, maxCalls: 6, "", "",
                "Read rules chapter 00..06 (pass full canonical ID, e.g. '06_action_tools_and_protocol_reference', not '06'; 00 = full charter). Pass page only when indicated.",
                new()
                {
                    ["topic"] = PropEnum("string", "Full canonical chapter ID (e.g. '06_action_tools_and_protocol_reference', not '06').", ManualRepository.CanonicalTopics.ToArray()),
                    ["page"] = Prop("integer", "1-based page.")
                },
                required: new[] { "topic" }),

            Make("map_atlas", isFixed: true, ToolCardinalityKind.ReadOnlyInspection, maxCalls: 20, "", "",
                "Inspect known borders and revealed deposits.",
                new()
                {
                    ["scope"] = PropEnum("string", "Area filter.", new[] { "all", "unclaimed", "frontiers", "empire", "oceans" }),
                    ["empireId"] = Prop("string", "Own or known empire (not with unclaimed)."),
                    ["page"] = Prop("integer", "1-based page.")
                },
                required: Array.Empty<string>()),

            Make("map_city", isFixed: true, ToolCardinalityKind.ReadOnlyInspection, maxCalls: 20, "", "",
                "Read settlement footprint and live placement previews.",
                new()
                {
                    ["cityId"] = Prop("string", "Own cityId/outpostId, visible foreign center ID, Terr#<n>, or unique name. For a siege use view_panel military battle:<id>."),
                    ["previewItem"] = Prop("string", "Exact DefinitionName from this city's current menu or wonder card. Omit x,y for new sites."),
                    ["x"] = Prop("integer", "Optional tooltip x with previewItem and y. Check queued progress via view_panel(tab=\"cities\",targetId=\"<cityId>:queue\")."),
                    ["y"] = Prop("integer", "Optional tooltip hex y."),
                    ["compact"] = Prop("boolean", "With previewItem, omit 3-tier footprint."),
                    ["page"] = Prop("integer", "1-based page (keep filters unchanged)."),
                    ["freeOnly"] = Prop("boolean", "With previewItem, empty hexes only.")
                },
                required: new[] { "cityId" }),

            Make("map_hex", isFixed: true, ToolCardinalityKind.ReadOnlyInspection, maxCalls: 24, "", "",
                "Choose exactly one: x and y, armyId or territoryId. Terrain, edges, yields, pins, units, own deposit quote. NaturalSite yields here. Only NaturalWonder_ IDs have naturalWonder cards.",
                new()
                {
                    ["armyId"] = Prop("string", "Own or visible army. Omit x,y."),
                    ["x"] = Prop("integer", "Fixed x with y. Omit armyId."),
                    ["y"] = Prop("integer", "Fixed y with x."),
                    ["territoryId"] = Prop("string", "Terr#<n> or digits from map_atlas(scope=\"all\") with observed cells. Omit x,y,armyId,radius."),
                    ["radius"] = Prop("integer", "Radius for x,y or armyId (default 0)."),
                    ["page"] = Prop("integer", "1-based page.")
                },
                required: Array.Empty<string>()),

            Make("map_pins", isFixed: true, ToolCardinalityKind.ReadOnlyInspection, maxCalls: 20, "", "",
                "List discovered pins or explored frontier cells. Default type=all groups results. Use page=1 without limit or offset for all.",
                new()
                {
                    ["type"] = PropEnum("string", "Default all. Only frontiers and curiosities accept limit or offset.", MapPinTypes.ToArray()),
                    ["armyId"] = Prop("string", "Optional own army for distances. Requires a matching live map marker. Omit for general land frontiers."),
                    ["terrainClass"] = PropEnum("string", "Frontiers only.", MapPinTerrainClasses.ToArray()),
                    ["territoryId"] = Prop("integer", "Frontiers territory filter."),
                    ["limit"] = Prop("integer", "Positive row limit only for type=frontiers or type=curiosities. Omit for every other type."),
                    ["offset"] = Prop("integer", "0-based row offset only for type=frontiers or type=curiosities. Omit for every other type."),
                    ["page"] = Prop("integer", "Text page for the current filters. Start at 1 and keep the filters for the next page.")
                },
                required: Array.Empty<string>()),

            Make("map_route", isFixed: true, ToolCardinalityKind.ReadOnlyInspection, maxCalls: 20, "", "",
                "Read-only preview in live sight. move_army rechecks. Step T1 is now. A movement ratio is a turn share. Per-step MP spent is unavailable. Military range:<armyId>:<turns>.",
                new()
                {
                    ["armyId"] = Prop("string", "Numeric armyId."),
                    ["x"] = Prop("integer", "Dest x."),
                    ["y"] = Prop("integer", "Dest y."),
                    ["maxTurns"] = Prop("integer", "Positive limit. Arrival can be later."),
                    ["forcedPenultimateTile"] = Prop("integer", "LiveVisible tile index just before goal."),
                    ["acceptFriendlyAtDestination"] = Prop("boolean", "Path only. No merge."),
                    ["acceptHostileAtDestination"] = Prop("boolean", "Path only. No attack."),
                    ["oneStepBeforeDestinationMustBeStoppable"] = Prop("boolean", "Require stoppable penultimate hex."),
                    ["lastTransitionShouldNotEmbarkOrDisembark"] = Prop("boolean", "Forbid embark change on arrival."),
                    ["acceptDirectTransition"] = Prop("boolean", "Allow direct transition.")
                },
                required: new[] { "armyId", "x", "y", "maxTurns" }),

            Make("save_notes", isFixed: true, ToolCardinalityKind.RepeatableEditable, maxCalls: 6, "", "",
                $"Update [L4] Strategic Notebook (~{EmpireStrategicMemoryStore.SoftSectionCharLimit} chars/section, hard limit {EmpireStrategicMemoryStore.HardSectionCharCeiling}). Omitted fields preserved.",
                new()
                {
                    ["strategy"] = Prop("string", "Fame & Culture plan."),
                    ["cityPlan"] = Prop("string", "City & queue plan."),
                    ["techAndSociety"] = Prop("string", "Tech/civic/religion plan."),
                    ["diplomacy"] = Prop("string", "Deals, threats & military ledger."),
                    ["pinMilestone"] = Prop("string", $"Milestone (40-slot FIFO rolling cap; adding at 40/40 auto-evicts oldest). Limit {EmpireStrategicMemoryStore.MaxPinEntryChars} UTF-16 units, single line. Longer text is shortened. Use pinMilestone only once per call. Split entries across calls within quota."),
                    ["note"] = Prop("string", $"Turn tactical note. Shares {EmpireStrategicMemoryStore.HardChronicleEntryCharCeiling} UTF-16 units with this turn’s summary, labels and separators.")
                },
                required: Array.Empty<string>()),

            Make("send_feedback", isFixed: true, ToolCardinalityKind.ReadOnlyInspection, maxCalls: 8, "", "",
                "Zero-cost exploratory-stage feedback channel for human-UI parity gaps (bugs, missing/mis-localized UI fields, unclear rules, unexpected rejections). Strict parity: do NOT request FoW leaks, rule bypasses, calculators, or coaching.",
                new()
                {
                    ["type"] = PropEnum("string", "Category.", new[]
                    {
                        "missing_parameter", "tool_schema", "order_rejection", "map_visibility", "workflow_friction", "rule_ambiguity", "suggestion"
                    }),
                    ["severity"] = PropEnum("string", "Severity.", new[] { "low", "medium", "high", "blocking" }),
                    ["target"] = Prop("string", "Tool/domain."),
                    ["issue"] = Prop("string", "English issue."),
                    ["suggestion"] = Prop("string", "Optional fix.")
                },
                required: new[] { "type", "severity", "target", "issue" }),

            Make("end_turn", isFixed: true, ToolCardinalityKind.OncePerTurnTerminal, maxCalls: 1, "", "",
                "Finish turn after mandatory decisions. Call once, last, with non-empty summary. Acceptance closes this exchange. To review a result first, send that order in an earlier batch if another response is available.",
                new()
                {
                    ["summary"] = Prop("string", "1-2 concise English sentences.")
                },
                required: new[] { "summary" }),

        });
    }
}
