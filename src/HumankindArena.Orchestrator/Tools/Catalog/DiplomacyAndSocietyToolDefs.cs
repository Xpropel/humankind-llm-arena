using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class TurnToolCatalog
{
    /// <summary>
    /// Static diplomacy enum for the tool schema (identical for all four empires).
    /// Native source: Amplitude.Mercury.Data.Simulation.DiplomaticAction (0..55), filtered by
    /// DepartmentOfForeignAffairs.GetDiplomaticActionFailureFlags into MajorRelations[].AvailableActions,
    /// plus 4 viewer-bound gift editor controls. Dynamically narrowed per call in DynamicActionSchemaPersonalizer.
    /// </summary>
    private static string[] DiplomacySchemaActions() => [.. DiplomacyActionCanonicalizer.CanonicalActions,
        "OpenGift","SetGiftAmount","SetGiftEntity","CancelGift"];

    private static void AddDiplomacyAndSocietyTools(List<ToolSpec> list)
    {
        list.AddRange(new[]
        {
            Make("advance_era", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 4, "", "",
                "Pick next-era culture or transcend=true with explicit defer (deferred choice needs culture_transition).",
                new()
                {
                    ["culture"] = Prop("string", "Culture DefinitionName."),
                    ["transcend"] = Prop("boolean", "Retain current culture."),
                    ["defer"] = Prop("boolean", "true=reserve, false=confirm.")
                },
                required: new[] { "defer" }),

            // Native source: NextFactionChoice pending culture confirmation eligibility.
            Make("culture_transition", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 2, "", "",
                "Confirm or cancel pending culture reservation.",
                new()
                {
                    ["op"] = PropEnum("string", "Op.", new[] { "confirm", "cancel" }),
                    ["target"] = Prop("string", "Pending culture DefinitionName.")
                },
                required: new[] { "op", "target" }),

            Make("resolve_event", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 10, "", "",
                "Resolve Narrative Event (eventId + numeric choice) or Osmosis ('osmosis:<key>' + 'purchase'|'discard').",
                new()
                {
                    ["eventId"] = Prop("string", "Exact eventId."),
                    ["choice"] = Prop("string", "Choice index or 'purchase'|'discard'.")
                },
                required: new[] { "eventId", "choice" }),

            Make("claim_wonder", isFixed: false, ToolCardinalityKind.OncePerTurnGlobal, maxCalls: 4, "", "",
                "Claim a listed wonder with CanClaimNow=true (spends Influence; check placement separately).",
                new()
                {
                    ["wonder"] = Prop("string", "Wonder DefinitionName.")
                },
                required: new[] { "wonder" }),

            // Native source: FactionDefinition.Affinity / MajorEmpire.DepartmentOfCulture -> EraAndCulture.AffinityTargets.Ability
            // (+ AffinityOrientation == "Merchant" for PowerInvestor); narrowed dynamically per call in AffinityPalette.cs.
            Make("use_affinity", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 4, "", "",
                "Activate Culture Affinity: agrarian/builder/scientist/militarist=>cityId; aesthete=>territoryId; expansionist=>armyId; merchant=>x,y. Re-invoking active mode toggles OFF.",
                new()
                {
                    ["ability"] = PropEnum("string", "Ability key.", new[]
                    {
                        "scientist_science_mode", "builder_industry_mode", "agrarian_steal_pop",
                        "militarist_raise_militia", "aesthete_culture_bomb", "expansionist_annex",
                        "merchant_power_investor"
                    }),
                    ["cityId"] = Prop("string", "Own cityId (agrarian/builder/scientist/militarist)."),
                    ["territoryId"] = Prop("string", "Own territoryId (aesthete)."),
                    ["armyId"] = Prop("string", "Own armyId (expansionist)."),
                    ["x"] = Prop("integer", "Deposit x (merchant)."),
                    ["y"] = Prop("integer", "Deposit y (merchant).")
                },
                required: new[] { "ability" }),


            // Native source: DepartmentOfScience research queue (move needs >=2, remove needs >=1); narrowed dynamically per call.
            Make("research_queue", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 12, "", "",
                "Edit research by exact DefinitionName: add(tech|techs), top(tech), move(from,to — 1 per response; multi-move batches hit QueueChanged and no reorder op exists), remove(index; drops linked children). Batches stop on error.",
                new()
                {
                    ["op"] = PropEnum("string", "Queue op.", new[] { "add", "top", "move", "remove" }),
                    ["techs"] = new Dictionary<string, object>
                    {
                        ["type"] = "array", ["minItems"] = 1,
                        ["description"] = "For add, use techs with exact research IDs in order.",
                        ["items"] = new Dictionary<string, object> { ["type"] = "string" }
                    },
                    ["tech"] = Prop("string", "Technology DefinitionName."),
                    ["index"] = Prop("integer", "Remove only (0-based)."),
                    ["from"] = Prop("integer", "Move source (0-based)."),
                    ["to"] = Prop("integer", "Move dest (0-based).")
                },
                required: new[] { "op" }),

            Make("enact_civic", isFixed: false, ToolCardinalityKind.OncePerTargetPerTurn, maxCalls: 4, "civic", "",
                "Enact unlocked Civic with Influence.",
                new()
                {
                    ["civic"] = Prop("string", "Civic DefinitionName."),
                    ["choice"] = Prop("integer", "Listed ChoiceIndex.")
                },
                required: new[] { "civic", "choice" }),

            Make("repeal_civic", isFixed: false, ToolCardinalityKind.OncePerTargetPerTurn, maxCalls: 2, "civic", "",
                "Repeal an enacted reversible civic (check price & links first).",
                new()
                {
                    ["civic"] = Prop("string", "Civic DefinitionName.")
                },
                required: new[] { "civic" }),

            Make("pick_tenet", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 4, "", "",
                "Pick a selectable tenet from religion panel (tier 0 founds).",
                new()
                {
                    ["tenet"] = Prop("string", "Tenet DefinitionName."),
                    ["religionAffinity"] = Prop("string", "Optional tier 1+ affinity ID.")
                },
                required: new[] { "tenet" }),

            Make("adopt_religion", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 4, "", "",
                "Convert State Religion to religionId.",
                new()
                {
                    ["religionId"] = Prop("integer", "Exact religionId (CanAdopt=true).")
                },
                required: new[] { "religionId" }),


            // Native source: DiplomaticAction (0..55) & GiftFimsInfo/CurrencyTypes (Invalid=0 excluded; Money=1, Influence=2).
            // currency is narrowed dynamically per call while keeping any non-zero gift draft currency clearable (amount=0).
            Make("diplomacy", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 16, "", "",
                "Diplomatic order for a listed empireId. The treaty/peace/demand/offer verbs are dynamically filtered by the live snapshot. This is not a fixed subset. The action enum pools names across contacts. Check each contact in view_panel(tab=\"diplomacy\") for current options. Numeric details require full contact. Gifts: OpenGift, SetGiftAmount(currency,amount), SetGiftEntity(giftEntityId,include), ProposeGift, CancelGift, AcceptGift, RefuseGift.",
                new()
                {
                    ["empireId"] = Prop("integer", "Action target. Copy a number with that action in the diplomacy overview."),
                    ["action"] = PropEnum("string", "Live-filtered DiplomaticAction.", DiplomacySchemaActions()),
                    ["currency"] = PropEnum("string", "SetGiftAmount only.", new[] { "Money", "Influence" }),
                    ["amount"] = Prop("number", "SetGiftAmount absolute amount (0 clears)."),
                    ["giftEntityId"] = Prop("string", "SetGiftEntity own asset ID."),
                    ["include"] = Prop("boolean", "SetGiftEntity: true=add, false=remove.")
                },
                required: new[] { "empireId", "action" }),

            // Native source: Map.MapPings.Items (withdraw for owned pings, acknowledge for received pings); narrowed per call.
            Make("map_ping", isFixed:false, ToolCardinalityKind.RepeatableEditable, int.MaxValue, "", "",
                "Create/withdraw/acknowledge native map message visible to players (see "+MapPingPanel.Selector+").",
                new()
                {
                    ["op"]=PropEnum("string","Op.",new[]{"create","withdraw","acknowledge"}),
                    ["content"]=PropEnum("string","Ping type (create): Defense, Offense, or Desire.",new[]{"Defense","Offense","Desire"}),
                    ["targetFilter"]=Prop("string","Audience (create)."),
                    ["expectedOwner"]=Prop("integer","Visible foreign empire (TileOwner)."),
                    ["x"]=Prop("integer","Explored x (create)."),
                    ["y"]=Prop("integer","Explored y (create)."),
                    ["reference"]=Prop("string","Current reference (withdraw/acknowledge).")
                }, new[]{"op"}),
            // Native source: DepartmentOfForeignAffairs grievances (*_all requires >=2 actionable grievances for one offender); narrowed per call.
            Make("grievance", isFixed: false, ToolCardinalityKind.OncePerTargetPerTurn, maxCalls: 6, "grievanceId", "",
                "demand/renounce one grievanceId, or demand_all/renounce_all with full listed grievanceIds csv.",
                new()
                {
                    ["empireId"] = Prop("integer", "Offender empire index."),
                    ["grievanceId"] = Prop("integer", "One ID (demand/renounce)."),
                    ["grievanceIds"] = Prop("string", "Full listed IDs csv (*_all)."),
                    ["action"] = PropEnum("string", "Live-filtered action (narrowed per snapshot from native grievances).", new[] { "demand", "renounce", "demand_all", "renounce_all" })
                },
                required: new[] { "empireId", "action" }),

            // Native source: Amplitude.Mercury.Data.Simulation.ResourceType (Luxury/Strategic) & ExternalTrade.Offers; narrowed per call.
            Make("trade_buy", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 24, "empireId", "resource",
                "Adjust foreign licenses (non-refundable setup fee). buy: new TOTAL count, buyAllAffordable=true, or category. reduce: smaller TOTAL (0 cancels).",
                new()
                {
                    ["empireId"] = Prop("integer", "Seller empire index."),
                    ["op"] = PropEnum("string", "buy or reduce.", new[] { "buy", "reduce" }),
                    ["resource"] = Prop("string", "Use this seller's resource ID (e.g. Resource12) or unique name from view_panel(tab=\"trade\",targetId=\"<empireId>\"). Check the seller's offer before buying."),
                    ["category"] = PropEnum("string", "With op=buy, buy entire class.", new[] { "Luxury", "Strategic" }),
                    ["count"] = Prop("integer", "New TOTAL count (0 with reduce cancels)."),
                    ["buyAllAffordable"] = Prop("boolean", "With op=buy & resource, buy max affordable.")
                },
                required: new[] { "empireId", "op" }),

            // Native sources: patronage currency (DepartmentOfForeignAffairs: Money/Influence), level (PatronageDefinition 0..3: None/Low/Medium/High).
            // treaty stays unconstrained string without PropEnum per GameplayParityTests.
            Make("minor_action", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 8, "", "",
                "Independent People: patronize(currency,level; None stops), treaty, rent_army(armyId), give_camp(armyId,outpostId).",
                new()
                {
                    ["minorId"] = Prop("integer", "Minor empire index."),
                    ["op"] = Prop("string", "Op: patronize|treaty|rent_army|give_camp."),
                    ["currency"] = PropEnum("string", "Currency.", new[] { "Money", "Influence" }),
                    ["level"] = PropEnum("string", "Tier ('None' stops).", new[] { "None", "Low", "Medium", "High" }),
                    ["treaty"] = Prop("string", "Treaty name from diplomacy panel."),
                    ["armyId"] = Prop("string", "Minor armyId (rent_army/give_camp)."),
                    ["outpostId"] = Prop("string", "Camp GUID (give_camp).")
                },
                required: new[] { "minorId", "op" }),


            Make("surrender_terms", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 6, "", "",
                "force (winner) or propose (own surrender): submit=false opens/reads/edits 1 term per call; submit=true confirms. accept/refuse/cancel/allow_ally take empireId & op only.",
                new()
                {
                    ["empireId"] = Prop("integer", "Opposing empire index."),
                    ["op"] = Prop("string", "Live-filtered op from active war/draft state: propose|force|accept|refuse|cancel|allow_ally."),
                    ["territories"] = Prop("string", "One territory index to include."),
                    ["demands"] = Prop("string", "One demand ID to include (keep D prefix)."),
                    ["excludeTerritories"] = Prop("string", "One territory ID to remove."),
                    ["excludeDemands"] = Prop("string", "One demand ID to remove (keep D prefix)."),
                    ["submit"] = Prop("boolean", "force/propose: false=open/edit, true=submit."),
                    ["vassalize"] = Prop("boolean", "Edit vassalization (submit=false).")
                },
                required: new[] { "empireId", "op" }),

            Make("consulate_action", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 6, "", "",
                "Embassy agreements, Leverage actions & Territory Demilitarization.",
                new()
                {
                    ["op"] = Prop("string", "Live-filtered DLC6 op: agreement|leverage|demilitarize (unavailable when ExpansionActive!=true)."),
                    ["empireId"] = Prop("integer", "Target empireId (agreement/leverage)."),
                    ["action"] = Prop("string", "Enabled button/leverage action from panel."),
                    ["agreement"] = Prop("string", "Agreement name (op='agreement')."),
                    ["territoryId"] = Prop("integer", "Target territoryId (demilitarize).")
                },
                required: new[] { "op" }),

            // Native source: InternationalCongress.Options (SideWithCrisisDeclarator / SideWithCrisisTargeted); narrowed per call in EnrichCongressAction.
            Make("congress_action", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: 6, "", "",
                "International Congress: vote/bribe civic or crisis, contribute_consensus, start_civic_vote.",
                new()
                {
                    ["op"] = Prop("string", "Live-filtered DLC6 op: vote_civic|bribe_civic|vote_crisis|bribe_crisis|contribute_consensus|start_civic_vote (cleared when ExpansionActive!=true)."),
                    ["choice"] = Prop("integer", "Civic/consensus choice index."),
                    ["crisisId"] = Prop("string", "Exact crisisId from panel (vote/bribe_crisis)."),
                    ["side"] = PropEnum("string", "Live-filtered crisis side (vote_crisis).", new[] { "declarator", "targeted" }),
                    ["empireId"] = Prop("integer", "Target empire (bribe)."),
                    ["civic"] = Prop("string", "Civic DefinitionName (start_civic_vote)."),
                    ["bribeCount"] = Prop("integer", "1..CanBuy (bribe_*).")
                },
                required: new[] { "op" }),

            Make("send_message", isFixed: false, ToolCardinalityKind.RepeatableEditable, maxCalls: int.MaxValue, "empireId", "",
                "Send English telegram to a living mutual contact (-1 broadcasts). No treaty/order effect.",
                new()
                {
                    ["empireId"] = Prop("integer", "Recipient (-1=public)."),
                    ["subject"] = Prop("string", "English subject."),
                    ["body"] = Prop("string", "English message.")
                },
                required: new[] { "empireId", "subject", "body" }),
        });
    }
}
