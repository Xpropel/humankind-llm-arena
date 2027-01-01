using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class TurnToolCatalog
{
    private static void AddSettlementAndEconomyTools(List<ToolSpec> list)
    {
        list.AddRange(new[]
        {
            // Native source: view.RenameChoices (narrowed dynamically per call in TurnToolCatalog.ApplyCompactRenameInput).
            Make("rename_entity",isFixed:false,ToolCardinalityKind.RepeatableEditable,maxCalls:20,"","",
                "Rename own eligible entity (untrusted display text).",
                new()
                {
                    ["kind"]=PropEnum("string","Entity kind.",new[]{"city","army","unit","squadron","religion"}),
                    ["entityId"]=Prop("string","Exact entityId."),
                    ["name"]=Prop("string","Nonblank name (no %)."),
                    ["confirm"]=Prop("boolean","Must be true.")
                },required:new[]{"kind","entityId","name","confirm"}),

            // Native source: Settlement.ConstructionQueue & EmpireWideConstruction participation (narrowed dynamically per call in DynamicActionSchemaPersonalizer.Economy.cs).
            Make("city_queue", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 20, "", "",
                "add item(+x,y) or items=[{item,x,y}]. top prepends one. Sites need x,y for add/top. Empire projects/shared holy sites use start_shared(item,x,y). shared/leave_shared use ParticipationDefinitionName. 0-based move edits one row (from,to). remove(index). One move/remove per city/response. After edits in that city wait for the next response.",
                new()
                {
                    ["cityId"] = Prop("string", "cityId."),
                    ["op"] = PropEnum("string", "Queue op.", new[] { "add", "top", "start_shared", "shared", "leave_shared", "move", "remove" }),
                    ["items"] = new Dictionary<string, object>
                    {
                        ["type"] = "array", ["minItems"] = 1,
                        ["description"] = "add only, instead of item. For [NeedsLiveVision] use only LiveVisible sites in map_city for that city and item.",
                        ["items"] = new Dictionary<string, object>
                        {
                            ["type"] = "object", ["additionalProperties"] = false,
                            ["properties"] = new Dictionary<string, object>
                            {
                                ["item"] = Prop("string", "Exact DefinitionName. Omit title."),
                                ["x"] = Prop("integer", "x."), ["y"] = Prop("integer", "y.")
                            },
                            ["required"] = new[] { "item" }
                        }
                    },
                    ["item"] = Prop("string", "add/top use exact DefinitionName."),
                    ["x"] = Prop("integer", "x."), ["y"] = Prop("integer", "y."),
                    ["from"] = Prop("integer", "From slot."),
                    ["to"] = Prop("integer", "To slot."),
                    ["index"] = Prop("integer", "Remove slot.")
                },
                required: new[] { "cityId", "op" }),

            // Native source: Amplitude.Mercury.Simulation.Construction/BuyOutType (None=0, Money=1, Influence=2, Population=4, Any=7); narrowed per call.
            Make("city_buyout", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 8, "", "",
                "Supply index=0 or item (only the current construction). Recheck a new head next response. Buy direct (cities id:buyout) via available=true, exact item (+x,y for sites).",
                new()
                {
                    ["cityId"] = Prop("string", "cityId."),
                    ["mode"] = PropEnum("string", "Currency.", new[] { "money", "pop", "influence" }),
                    ["available"] = Prop("boolean", "true needs item. Omit for queue. Affordable districts need an unqueued site."),
                    ["index"] = Prop("integer", "0 for queue head. Omit if direct."),
                    ["item"] = Prop("string", "Required without index. Match [0] uniquely if queued."),
                    ["x"] = Prop("integer", "Hex x (with y)."),
                    ["y"] = Prop("integer", "Hex y (with x).")
                },
                required: new[] { "cityId", "mode" }),

            // Native source: Settlement.PopulationAssignedTo{Food,Industry,Money,Science} & WorkplaceNumberOfSlots (canonical 4-slot FIMS set).
            Make("city_workers", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 12, "", "",
                "Move workers FROM job (source) TO toJob (destination) in one city. Check occupied, free and movable counts. Captured cities allow only food or money targets.",
                new()
                {
                    ["cityId"] = Prop("string", "cityId."),
                    ["job"] = PropEnum("string", "Source with workers.", new[] { "food", "industry", "money", "science" }),
                    ["delta"] = Prop("integer", "Positive count."),
                    ["toJob"] = PropEnum("string", "Destination with space.", new[] { "food", "industry", "money", "science" })
                },
                required: new[] { "cityId", "job", "delta", "toJob" }),

            Make("found_outpost", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 4, "armyId", "",
                "actions:army:<armyId> checks only the army's current tile. See rules/camp_unit_cost for ArmySettleCampInstantUnitCost. Unclaimed hex label is border status only. TerritoryAlreadyClaimed may apply. "+FoundingMovement.Rule+" A route alone does not confirm founding. NoOutpostCenter/NoPOIAllowed on deposit hexes; pick adjacent land. Settlers use army_upkeep(op=\"move_settler_found\"). RouteCommittedInTransit=march queued; check GoTo.",
                new()
                {
                    ["armyId"] = Prop("string", "Own armyId."),
                    ["mode"] = PropEnum("string", "direct uses the current LiveVisible tile. move requests a real move-and-found order. SettlementCursorUnconfirmed means no order sent. Check GoTo.", new[] { "direct", "move" }),
                    ["convertIntoCity"] = Prop("boolean", "false=camp, true=city. Check CreateCamp site quote first."),
                    ["maxTurns"] = Prop("integer", "Required and positive for move. Under fog omit all other route options, even false flags. Only ExploredFogged qualifies. Detected alone is insufficient."),
                    ["forcedPenultimateTile"] = Prop("integer", "Optional penultimate tile index."),
                    ["acceptFriendlyAtDestination"] = Prop("boolean", "Allow friendly at dest."),
                    ["acceptHostileAtDestination"] = Prop("boolean", "Allow hostile at dest."),
                    ["oneStepBeforeDestinationMustBeStoppable"] = Prop("boolean", "Require stoppable penultimate hex."),
                    ["lastTransitionShouldNotEmbarkOrDisembark"] = Prop("boolean", "Forbid embark change on arrival."),
                    ["acceptDirectTransition"] = Prop("boolean", "Allow direct transition."),
                    ["x"] = Prop("integer", "Site x."),
                    ["y"] = Prop("integer", "Site y.")
                },
                required: new[] { "armyId", "mode", "convertIntoCity", "x", "y" }),

            Make("upgrade_outpost", isFixed: false, ToolCardinalityKind.OncePerTargetPerTurn, maxCalls: 4, "outpostId", "",
                "Upgrade a completed Outpost to City with Influence. Recheck all prices in cities after each upgrade, even for zero quotes.",
                new()
                {
                    ["outpostId"] = Prop("string", "Outpost settlementGuid.")
                },
                required: new[] { "outpostId" }),

            Make("attach_outpost", isFixed: false, ToolCardinalityKind.OncePerTargetPerTurn, maxCalls: 6, "outpostId", "",
                "Attach completed outpost to cityId (check quote in cities panel).",
                new()
                {
                    ["cityId"] = Prop("string", "Receiving cityId."),
                    ["outpostId"] = Prop("string", "Adjacent outpostId.")
                },
                required: new[] { "cityId", "outpostId" }),

            Make("detach_territory", isFixed: false, ToolCardinalityKind.OncePerTargetPerTurn, maxCalls: 4, "territoryId", "",
                "Detach non-main territoryId from cityId into an Outpost.",
                new()
                {
                    ["cityId"] = Prop("string", "Parent cityId."),
                    ["territoryId"] = Prop("integer", "Non-main territoryId.")
                },
                required: new[] { "cityId", "territoryId" }),

            // Native source: PowerInvestor eligibility (invest) & Construction/BuyOutType (Money=1, Influence=2, Population=4; unlike GiftFimsInfo.CurrencyTypes which omits Population); narrowed per call.
            Make("develop_deposit", isFixed: false, ToolCardinalityKind.OncePerTargetPerTurn, maxCalls: 6, "x", "y",
                "Invest (Power Investor) or direct buyout (needs cityId, item, currency) on deposit at (x,y); check map_hex(x,y).",
                new()
                {
                    ["op"] = PropEnum("string", "Operation.", new[] { "invest", "buyout" }),
                    ["cityId"] = Prop("string", "City GUID (buyout)."),
                    ["item"] = Prop("string", "Extractor DefinitionName (buyout)."),
                    ["currency"] = PropEnum("string", "Buyout currency.", new[] { "Money", "Influence", "Population" }),
                    ["x"] = Prop("integer", "Deposit x."),
                    ["y"] = Prop("integer", "Deposit y.")
                },
                required: new[] { "op", "x", "y" }),

            // Static template keeps SimulationOrderToolHandler.CityAdminOps (11 ops).
            // Live narrowing via DynamicActionSchemaPersonalizer.EnrichCityAdmin from Settlement.CanPerform*, ArtificialWonder.Unclaim,
            // EmpireInfo.ChangeCapitalRemainingCooldown, BuiltInfrastructures, AbsorbableCities, and PurchasableTerritories.
            Make("city_admin", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 8, "", "",
                "unclaim_wonder: pass op & item only (omit cityId). Other ops need cityId: merge_city(+targetCityId), buy_territory(+territoryId), liberate(+detachAllTerritories), policy(item OR priorityOrder, never both. Reassigns all specialists now. No engine dry-run. Check Workplaces or use city_workers for single-slot moves), remove_improvement(item+confirm=true — built Infrastructures only; raze districts via city_queue item=\"ConstructibleAction_RazeDistrict\" on a confirmed CityActionSites hex). Check live cost and duration for procession, inquisition, banish and sacrifice.",
                new()
                {
                    ["op"] = PropEnum("string", "Admin op.", SimulationOrderToolHandler.CityAdminOps.ToArray()),
                    ["cityId"] = Prop("string", "Required except unclaim_wonder."),
                    ["confirm"] = Prop("boolean", "true to confirm remove_improvement."),
                    ["detachAllTerritories"] = Prop("boolean", "Required for liberate."),
                    ["targetCityId"] = Prop("string", "Absorbing cityId (merge_city)."),
                    ["territoryId"] = Prop("integer", "Neighbour territoryId (buy_territory)."),
                    ["item"] = Prop("string", "Wonder, built improvement or policy preset DefinitionName. For Expert omit item and use priorityOrder."),
                    ["priorityOrder"] = Prop("string", "Expert policy. Omit item. CSV in priority order (Food,Industry,Science,Money once each). Reassigns all now. No dry run.")
                },
                required: new[] { "op" }),

            // Native source: Amplitude.Mercury.Simulation.UnitSpawnType (excluding None/Count), mirrored in UnitSpawnTypeNames.All.
            Make("change_unit_spawn_position", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 4, "", "",
                "Change a city's default spawn point for free. Use x+y or tileIndex. Check a ready (cityId, spawnType@x,y) for that city. The enum lists types only.",
                new()
                {
                    ["cityId"] = Prop("string", "Own City GUID."),
                    ["spawnType"] = PropEnum("string", "Spawn slot.", UnitSpawnTypeNames.All.ToArray()),
                    ["x"] = Prop("integer", "Spawn hex x (with y)."),
                    ["y"] = Prop("integer", "Spawn hex y (with x)."),
                    ["tileIndex"] = Prop("integer", "Alternative to x,y.")
                },
                required: new[] { "cityId", "spawnType" }),

        });
    }
}
