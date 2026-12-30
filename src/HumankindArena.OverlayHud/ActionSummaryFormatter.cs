using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.OverlayHud;

public enum ActionOutcomeKind
{
    Succeeded,
    PendingVerification,
    Failed
}

public sealed record FormattedActionSummary(
    string CategoryTag,
    Color CategoryColor,
    string Description,
    ActionOutcomeKind Outcome,
    string OutcomeLabel);

/// <summary>
/// Translates all 7 HUMANKIND LLM Action Families, diplomatic telegrams, and execution
/// errors into concise spectator summaries and detailed diagnostics.
/// </summary>
public static class ActionSummaryFormatter
{
    private static readonly Dictionary<string, string> KnownCultures = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DefaultTribe"] = "Nomadic Tribe",
        ["Assyria"] = "Assyrians",
        ["Babylon"] = "Babylonians",
        ["Egypt"] = "Egyptians",
        ["EgyptianKingdom"] = "Egyptians",
        ["Harappans"] = "Harappans",
        ["HarappanCivilization"] = "Harappans",
        ["Hittites"] = "Hittites",
        ["HittiteEmpire"] = "Hittites",
        ["Mycenaeans"] = "Mycenaeans",
        ["MycenaeanCivilization"] = "Mycenaeans",
        ["Nubians"] = "Nubians",
        ["Nubia"] = "Nubians",
        ["Olmecs"] = "Olmecs",
        ["OlmecCivilization"] = "Olmecs",
        ["Phoenicians"] = "Phoenicians",
        ["Phoenicia"] = "Phoenicians",
        ["Zhou"] = "Zhou",
        ["ZhouChina"] = "Zhou",
        ["Aksumites"] = "Aksumites",
        ["Carthaginians"] = "Carthaginians",
        ["Celts"] = "Celts",
        ["Goths"] = "Goths",
        ["Greeks"] = "Greeks",
        ["Huns"] = "Huns",
        ["Mauryans"] = "Mauryans",
        ["Maya"] = "Maya",
        ["Persians"] = "Persians",
        ["Romans"] = "Romans",
        ["Aztecs"] = "Aztecs",
        ["Byzantines"] = "Byzantines",
        ["English"] = "English",
        ["Franks"] = "Franks",
        ["Ghanaians"] = "Ghanaians",
        ["Khmer"] = "Khmer",
        ["Mongols"] = "Mongols",
        ["Norsemen"] = "Norsemen",
        ["Teutons"] = "Teutons",
        ["Umayyads"] = "Umayyads",
        ["Dutch"] = "Dutch",
        ["EdoJapanese"] = "Edo Japanese",
        ["Haudenosaunee"] = "Haudenosaunee",
        ["Joseon"] = "Joseon",
        ["Ming"] = "Ming",
        ["Mughals"] = "Mughals",
        ["Ottomans"] = "Ottomans",
        ["Poles"] = "Poles",
        ["Spanish"] = "Spanish",
        ["Venetians"] = "Venetians",
        ["AustroHungarians"] = "Austro-Hungarians",
        ["British"] = "British",
        ["French"] = "French",
        ["Germans"] = "Germans",
        ["Italians"] = "Italians",
        ["Mexicans"] = "Mexicans",
        ["PersiansIndustrial"] = "Persians",
        ["Russians"] = "Russians",
        ["Siamese"] = "Siamese",
        ["Zulu"] = "Zulu",
        ["Americans"] = "Americans",
        ["Australians"] = "Australians",
        ["Brazilians"] = "Brazilians",
        ["Chinese"] = "Chinese",
        ["EgyptiansContemporary"] = "Contemporary Egyptians",
        ["Indians"] = "Indians",
        ["Japanese"] = "Japanese",
        ["Soviets"] = "Soviets",
        ["Swedes"] = "Swedes",
        ["Turks"] = "Turks"
    };

    private static readonly Dictionary<string, string> KnownTechs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Domestication"] = "Domestication",
        ["Carpentry"] = "Carpentry",
        ["Calendar"] = "Calendar",
        ["Fishing"] = "Fishing",
        ["Pottery"] = "Pottery",
        ["CityDefense"] = "City Defense",
        ["BronzeWorking"] = "Bronze Working",
        ["Sailing"] = "Sailing",
        ["Masonry"] = "Masonry",
        ["Irrigation"] = "Irrigation",
        ["Writing"] = "Writing",
        ["Wheel"] = "The Wheel",
        ["Astrology"] = "Astrology",
        ["TradeExpeditions"] = "Trade Expeditions",
        ["HorsebackRiding"] = "Horseback Riding",
        ["StandingArmy"] = "Standing Army",
        ["Philosophy"] = "Philosophy",
        ["OrganizedWarfare"] = "Organized Warfare",
        ["IronWorking"] = "Iron Working",
        ["Fortifications"] = "Fortifications"
    };

    private static readonly Dictionary<string, string> KnownConstructibles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Food"] = "Farmers Quarter",
        ["Industry"] = "Makers Quarter",
        ["Money"] = "Market Quarter",
        ["Science"] = "Research Quarter",
        ["Common_Tribesmen"] = "Tribesmen",
        ["LandUnit_Era0_Common_Tribesmen"] = "Tribesmen",
        ["ConstructibleAction_CampRelocationCenter"] = "Outpost Relocation"
    };

    private static readonly Dictionary<string, string> KnownDiplomaticActions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DeclareSurpriseWar"] = "Declare surprise war",
        ["DeclareFormalWar"] = "Declare formal war",
        ["ProposeWhitePeace"] = "Propose white peace",
        ["AcceptWhitePeace"] = "Accept white peace",
        ["RefuseWhitePeace"] = "Refuse white peace",
        ["ProposeToSurrender"] = "Propose surrender terms",
        ["AcceptSurrender"] = "Accept surrender",
        ["RefuseSurrender"] = "Refuse surrender",
        ["ProposeNonAggressionPact"] = "Propose a non-aggression pact",
        ["AcceptNonAggressionPact"] = "Accept a non-aggression pact",
        ["ProposeAlliance"] = "Propose an alliance",
        ["AcceptAlliance"] = "Accept an alliance",
        ["BreakAlliance"] = "Break the alliance",
        ["ProposeOpenBorders"] = "Propose open borders",
        ["AcceptOpenBorders"] = "Accept open borders",
        ["ProposeTradeAllResources"] = "Propose trade in all resources",
        ["AcceptTradeAllResources"] = "Accept trade in all resources",
        ["ProposeTradeLuxuries"] = "Propose luxury trade",
        ["ProposeTradeStrategics"] = "Propose strategic resource trade",
        ["ProposeSharedMaps"] = "Propose map sharing",
        ["OfferGift"] = "Offer a gift",
        ["Insult"] = "Insult",
        ["Praise"] = "Praise"
    };

    private static readonly Regex PrefixRegex = new(
        @"^(Civilization_Era\d+_|Technology_Era\d+_|LandUnit_Era\d+_|NavalUnit_Era\d+_|AirUnit_Era\d+_|Unit_Era\d+_|Extension_Base_|Extension_Era\d+_|District_Era\d+_|Improvement_Era\d+_|Improvement_|Constructible_|Civic_Era\d+_|Civic_|Tenet_|ArtificialWonder_|SharedProject_)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string FormatFactionDisplay(string? factionName, string? localizedName, int? eraIndex)
    {
        // Game-localized labels and names supplied by older saves take precedence.
        if (!string.IsNullOrWhiteSpace(localizedName) &&
            !localizedName.StartsWith("%", StringComparison.Ordinal) &&
            !localizedName.Contains("Civilization_", StringComparison.OrdinalIgnoreCase))
        {
            return localizedName.Trim();
        }

        if (string.IsNullOrWhiteSpace(factionName))
            return eraIndex is >= 0 ? $"Era {eraIndex} · Unknown culture" : "Unknown culture";

        string shortKey = PrefixRegex.Replace(factionName.Trim(), string.Empty);
        if (KnownCultures.TryGetValue(shortKey, out string? name))
            return name;

        return CleanIdentifier(shortKey);
    }

    public static string FormatEntityName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "?";
        string trimmed = raw.Trim();
        if (KnownConstructibles.TryGetValue(trimmed, out string? fullName))
            return fullName;

        string shortKey = PrefixRegex.Replace(trimmed, string.Empty);
        if (KnownCultures.TryGetValue(shortKey, out string? culture))
            return culture;
        if (KnownTechs.TryGetValue(shortKey, out string? tech))
            return tech;
        if (KnownConstructibles.TryGetValue(shortKey, out string? item))
            return $"{item} ({shortKey})";

        return CleanIdentifier(shortKey);
    }

    public static bool ShouldHideFromStream(string? actionType)
    {
        if (string.IsNullOrWhiteSpace(actionType)) return true;
        return actionType.Equals("end_turn", StringComparison.OrdinalIgnoreCase) ||
               actionType.Equals("mark_notification_read", StringComparison.OrdinalIgnoreCase);
    }

    public static FormattedActionSummary FormatAction(
        string actionType,
        IReadOnlyDictionary<string, string>? parameters,
        bool succeeded,
        string? orderResponse,
        string? message)
    {
        var p = parameters != null
            ? new Dictionary<string, string>(parameters, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        string act = (actionType ?? string.Empty).Trim().ToLowerInvariant();
        var (outcome, outcomeLabel) = ClassifyOutcome(succeeded, orderResponse);

        string tag;
        Color color;
        string desc;

        switch (act)
        {
            // Family 1: Events
            case "choose_narrative_event":
                tag = "Event";
                color = Color.FromArgb(206, 147, 216);
                desc = $"Event #{GetAny(p, "eventGuid", "narrativeEventGuid", "guid")} → choice {GetAny(p, "choiceIndex", "choice", "optionIndex")}";
                break;

            case "resolve_osmosis_event":
                tag = "Osmosis";
                color = Color.FromArgb(206, 147, 216);
                desc = $"Cultural osmosis #{Get(p, "eventIndex")} ({Get(p, "decision", "purchase")})";
                break;

            // Family 2: Culture, Tech, Civics, Religion, Wonders
            case "evolve_culture":
                tag = "Culture";
                color = Color.FromArgb(255, 213, 79);
                string cult = GetAny(p, "factionName", "cultureName", "nextFactionName", "culture");
                desc = $"Evolve into {FormatEntityName(cult)}";
                break;

            case "transcend_culture":
                tag = "Culture";
                color = Color.FromArgb(255, 213, 79);
                desc = "Transcend and keep the current culture";
                break;

            case "adopt_culture":
                tag = "Culture";
                color = Color.FromArgb(255, 213, 79);
                string adoptCult = GetAny(p, "factionName", "cultureName", "nextFactionName", "culture");
                desc = $"Select {FormatEntityName(adoptCult)}";
                break;

            case "confirm_culture_change":
                tag = "Culture";
                color = Color.FromArgb(255, 213, 79);
                desc = "Confirm culture change";
                break;

            case "cancel_culture_change":
                tag = "Culture";
                color = Color.FromArgb(255, 213, 79);
                desc = $"Cancel culture change ({FormatEntityName(Get(p, "expectedCulture"))})";
                break;

            case "enqueue_technology":
                tag = "Research";
                color = Color.FromArgb(79, 195, 247);
                desc = $"Queue {FormatEntityName(GetAny(p, "technologyName", "techName", "technology"))}";
                break;

            case "remove_technology":
                tag = "Research";
                color = Color.FromArgb(79, 195, 247);
                desc = $"Remove {FormatEntityName(GetAny(p, "technologyName", "techName"))} from research";
                break;

            case "activate_civic":
                tag = "Civic";
                color = Color.FromArgb(179, 157, 219);
                desc = $"Enact {FormatEntityName(GetAny(p, "civicName", "civic"))} (choice {GetAny(p, "choiceIndex", "choice")})";
                break;

            case "cancel_civic":
                tag = "Civic";
                color = Color.FromArgb(179, 157, 219);
                desc = $"Cancel {FormatEntityName(GetAny(p, "civicName", "civic"))}";
                break;

            case "choose_religious_tenet":
                tag = "Religion";
                color = Color.FromArgb(255, 224, 130);
                desc = $"Choose tenet {FormatEntityName(Get(p, "tenetName"))}";
                break;

            case "change_state_religion":
                tag = "Religion";
                color = Color.FromArgb(255, 224, 130);
                desc = $"Adopt state religion #{Get(p, "religionIndex")}";
                break;

            case "claim_wonder":
                tag = "Wonder";
                color = Color.FromArgb(255, 183, 77);
                desc = $"Claim {FormatEntityName(Get(p, "wonderName"))}";
                break;

            case "use_affinity_ability":
                tag = "Affinity";
                color = Color.FromArgb(255, 213, 79);
                desc = $"Use {Get(p, "ability")}";
                break;

            // Family 3: Settlements & Economy
            case "found_outpost":
                tag = "Outpost";
                color = Color.FromArgb(129, 199, 132);
                string tileSuffix = FormatTileSuffix(p);
                string armyStr = GetAny(p, "armyGuid", "unitArmyGuid");
                string terrHint = GetAny(p, "territoryIndex", "territoryId");
                string whereHint = !string.IsNullOrEmpty(tileSuffix)
                    ? tileSuffix
                    : (terrHint != "?" ? $" in territory #{terrHint}" : string.Empty);
                bool asCity = Get(p, "convertIntoCity", "false").Equals("true", StringComparison.OrdinalIgnoreCase);
                desc = asCity
                    ? $"Found city · Army #{armyStr}{whereHint}"
                    : $"Found outpost · Army #{armyStr}{whereHint}";
                break;

            case "evolve_outpost_to_city":
                tag = "City";
                color = Color.FromArgb(102, 187, 106);
                desc = $"Upgrade outpost #{Get(p, "settlementGuid")} to a city";
                break;

            case "attach_territory_to_city":
                tag = "Territory";
                color = Color.FromArgb(129, 199, 132);
                string campId = GetAny(p, "campSettlementGuid", "outpostGuid");
                string cityId = GetAny(p, "citySettlementGuid", "settlementGuid", "cityGuid");
                desc = campId != "?"
                    ? $"Attach outpost #{campId} to city #{cityId}"
                    : $"Attach territory #{GetAny(p, "territoryIndex", "territoryId")} to city #{cityId}";
                break;

            case "detach_territory_from_city":
                tag = "Territory";
                color = Color.FromArgb(129, 199, 132);
                desc = $"Detach territory #{Get(p, "territoryIndex")} from city #{GetAny(p, "citySettlementGuid", "settlementGuid")}";
                break;

            case "enqueue_construction":
                tag = "Build";
                color = Color.FromArgb(255, 171, 145);
                string item = GetAny(p, "constructibleName", "constructionName", "itemName", "buildingName", "unitName");
                string cityRef = GetAny(p, "settlementGuid", "citySettlementGuid", "cityGuid");
                desc = $"City #{cityRef} · Queue {FormatEntityName(item)}{FormatTileSuffix(p)}";
                break;

            case "leave_shared_project":
                tag = "Project";
                color = Color.FromArgb(255, 171, 145);
                desc = $"City #{Get(p, "settlementGuid")} · Leave {FormatEntityName(Get(p, "constructibleName"))}";
                break;

            case "participate_shared_project":
                tag = "Project";
                color = Color.FromArgb(255, 171, 145);
                desc = $"City #{Get(p, "settlementGuid")} · Join {FormatEntityName(GetAny(p, "constructibleName", "constructionName"))}";
                break;

            case "rename_simulation_entity":
                tag = "Rename";
                color = Color.FromArgb(255, 171, 145);
                desc = $"Rename entity #{Get(p, "entityGuid")}";
                break;

            case "remove_settlement_improvement":
                tag = "City";
                color = Color.FromArgb(255, 171, 145);
                desc = $"City #{Get(p, "settlementGuid")} · Remove {FormatEntityName(Get(p, "improvementName"))}";
                break;

            case "remove_construction":
                tag = "Build";
                color = Color.FromArgb(255, 171, 145);
                desc = $"City #{Get(p, "settlementGuid")} · Remove queue entry #{Get(p, "constructionIndex")}";
                break;

            case "buyout_construction":
                tag = "Buyout";
                color = Color.FromArgb(255, 213, 79);
                desc = $"City #{Get(p, "settlementGuid")} · Buy out construction ({Get(p, "currency", "Money")})";
                break;

            case "adjust_workplace_population":
                tag = "Workers";
                color = Color.FromArgb(165, 214, 167);
                desc = $"City #{Get(p, "settlementGuid")} · Adjust {GetAny(p, "workplace", "domain")} ({GetAny(p, "delta", "quantity")})";
                break;

            case "invest_resource_deposit":
                tag = "Resource";
                color = Color.FromArgb(165, 214, 167);
                desc = $"Invest in deposit #{Get(p, "depositIndex")}";
                break;

            case "buyout_available_construction":
                tag = "Buyout";
                color = Color.FromArgb(165, 214, 167);
                desc = $"Settlement #{Get(p, "settlementGuid")} · Buy {Get(p, "constructibleName")} ({Get(p, "currency")})";
                break;

            // Family 4: Movement & Armies
            case "move_army":
                tag = "Move";
                color = Color.FromArgb(128, 222, 234);
                string dest = FormatTileOnly(p);
                desc = $"Army #{Get(p, "armyGuid")} → {(string.IsNullOrEmpty(dest) ? "?" : dest)}";
                break;

            case "toggle_auto_explore":
                tag = "Explore";
                color = Color.FromArgb(77, 208, 225);
                bool on = !Get(p, "enabled", "true").Equals("false", StringComparison.OrdinalIgnoreCase);
                desc = $"Army #{Get(p, "armyGuid")} · Auto-explore {(on ? "on" : "off")}";
                break;

            case "cancel_army_movement":
                tag = "Move";
                color = Color.FromArgb(128, 222, 234);
                desc = $"Cancel movement for army #{Get(p, "armyGuid")}";
                break;

            case "ransack_tile":
                tag = "Ransack";
                color = Color.FromArgb(255, 138, 101);
                desc = $"Army #{Get(p, "armyGuid")} · Ransack{FormatTileSuffix(p)}";
                break;

            case "split_army":
                tag = "Split";
                color = Color.FromArgb(128, 222, 234);
                desc = $"Split army #{Get(p, "armyGuid")} → {FormatTileOnly(p)}";
                break;

            case "transfer_units":
                tag = "Transfer";
                color = Color.FromArgb(128, 222, 234);
                desc = $"Move units from army #{Get(p, "sourceArmyGuid")} to army #{Get(p, "targetArmyGuid")}";
                break;

            case "upgrade_units":
                tag = "Upgrade";
                color = Color.FromArgb(128, 222, 234);
                desc = $"Upgrade units in #{Get(p, "entityGuid")}";
                break;

            case "heal_units":
                tag = "Heal";
                color = Color.FromArgb(129, 199, 132);
                desc = $"Heal units in #{Get(p, "entityGuid")}";
                break;

            case "disband_army":
                tag = "Disband";
                color = Color.FromArgb(189, 189, 189);
                desc = $"Disband army #{Get(p, "armyGuid")}";
                break;

            // Family 5: Option A Combat
            case "attack_target":
                tag = "Attack";
                color = Color.FromArgb(239, 83, 80);
                desc = $"Army #{GetAny(p, "attackerArmyGuid", "armyGuid")} → target #{GetAny(p, "targetGuid", "defenderGuid")}";
                break;

            case "reinforce_battle":
                tag = "Support";
                color = Color.FromArgb(239, 83, 80);
                desc = $"Army #{Get(p, "armyGuid")} · Reinforce battle #{Get(p, "battleGuid")}";
                break;

            case "confirm_battle":
                tag = "Battle";
                color = Color.FromArgb(239, 83, 80);
                desc = $"Confirm battle #{Get(p, "battleGuid")}";
                break;

            case "instant_resolve_battle":
                tag = "Resolve";
                color = Color.FromArgb(239, 83, 80);
                desc = $"Instantly resolve battle #{Get(p, "battleGuid")}";
                break;

            case "set_battle_ai_control":
                tag = "Control";
                color = Color.FromArgb(255, 112, 67);
                desc = $"Battle #{Get(p, "battleGuid")} · AI control {Get(p, "enabled")}";
                break;

            case "retreat_battle":
                tag = "Retreat";
                color = Color.FromArgb(255, 167, 38);
                desc = $"Retreat from battle #{Get(p, "battleGuid")}";
                break;

            case "manage_siege":
                tag = "Siege";
                color = Color.FromArgb(239, 83, 80);
                desc = $"Battle #{Get(p, "battleGuid")} · {Get(p, "decision")}";
                break;

            case "acknowledge_battle_result":
                tag = "Result";
                color = Color.FromArgb(255, 138, 128);
                desc = $"Acknowledge battle #{Get(p, "battleGuid")}";
                break;

            case "missile_strike":
                tag = "Missile";
                color = Color.FromArgb(255, 112, 67);
                desc = $"Missile strike · Squadron #{Get(p, "squadronGuid")}, unit #{Get(p, "unitGuid")}{FormatTileSuffix(p)}";
                break;

            case "nuclear_strike":
                tag = "Nuclear";
                color = Color.FromArgb(239, 83, 80);
                desc = $"Nuclear strike · Squadron #{Get(p, "squadronGuid")}, unit #{Get(p, "unitGuid")}{FormatTileSuffix(p)}";
                break;

            // Family 6: Diplomacy
            case "diplomatic_action":
                tag = "Diplomacy";
                color = Color.FromArgb(244, 143, 177);
                string dipAct = Get(p, "action");
                string dipLabel = KnownDiplomaticActions.TryGetValue(dipAct, out string? mapped) ? mapped : dipAct;
                desc = $"E{GetAny(p, "otherEmpireIndex", "targetEmpireIndex")} · {dipLabel}";
                break;

            case "grievance_action":
                tag = "Grievance";
                color = Color.FromArgb(244, 143, 177);
                desc = $"E{Get(p, "otherEmpireIndex")} · {Get(p, "action")}";
                break;

            case "grievance_action_batch":
                tag = "Grievance";
                color = Color.FromArgb(244, 143, 177);
                desc = $"E{Get(p, "otherEmpireIndex")} · {Get(p, "action")} [{Get(p, "grievanceIds")}]";
                break;

            case "configure_surrender_terms":
                tag = "Terms";
                color = Color.FromArgb(244, 143, 177);
                desc = $"Draft surrender terms for E{Get(p, "otherEmpireIndex")}";
                break;

            case "trade_resource":
                tag = "Trade";
                color = Color.FromArgb(255, 213, 79);
                string resName = p.ContainsKey("buyAllCategory") ? Get(p, "buyAllCategory") : Get(p, "resourceType");
                desc = $"Trade {resName} with E{Get(p, "otherEmpireIndex")}";
                break;

            case "patronize_minor":
                tag = "Minor";
                color = Color.FromArgb(144, 202, 249);
                desc = $"Patronize Independent People #{Get(p, "minorEmpireIndex")} ({Get(p, "currency")})";
                break;

            case "minor_treaty":
                tag = "Minor";
                color = Color.FromArgb(144, 202, 249);
                desc = $"Independent People #{Get(p, "minorEmpireIndex")} · {Get(p, "treaty")}";
                break;

            case "rent_mercenary_army":
                tag = "Hire";
                color = Color.FromArgb(255, 138, 101);
                desc = $"Hire mercenary army #{Get(p, "armyGuid")}";
                break;

            case "vote_congress":
                tag = "Congress";
                color = Color.FromArgb(179, 157, 219);
                desc = $"Vote in the Congress of Humankind ({Get(p, "action")})";
                break;

            // Family 7: Telegrams & Scratchpad
            case "send_diplomatic_telegram":
                tag = "Telegram";
                color = Color.FromArgb(255, 241, 118);
                string rec = GetAny(p, "recipientEmpireIndex", "targetEmpireIndex");
                string targetStr = rec is "-1" or "?" ? "Broadcast" : $"To E{rec}";
                string subj = Get(p, "subject", string.Empty);
                string body = Get(p, "message", string.Empty);
                string preview = !string.IsNullOrEmpty(subj) ? subj : body;
                desc = $"{targetStr}: {Truncate(preview, 32)}";
                break;

            case "update_strategic_scratchpad":
                tag = "Notes";
                color = Color.FromArgb(144, 164, 174);
                string note = Get(p, "turnNote", string.Empty);
                if (string.IsNullOrWhiteSpace(note)) note = Get(p, "strategicGoals", string.Empty);
                desc = string.IsNullOrWhiteSpace(note)
                    ? "Update strategic notes"
                    : $"Save note · {Truncate(note, 34)}";
                break;

            case "end_turn":
                tag = "Turn";
                color = Color.FromArgb(129, 199, 132);
                desc = "End turn";
                break;

            default:
                tag = "Action";
                color = Color.FromArgb(176, 190, 197);
                desc = $"{actionType}";
                break;
        }

        if (outcome == ActionOutcomeKind.Failed && !string.IsNullOrWhiteSpace(message))
        {
            string shortErr = ShortenError(message);
            if (!string.IsNullOrEmpty(shortErr))
                desc = $"{desc} ({shortErr})";
        }

        return new FormattedActionSummary(tag, color, desc, outcome, outcomeLabel);
    }

    public static string ExplainActionAuditDetail(
        string actionType,
        IReadOnlyDictionary<string, string>? parameters,
        bool succeeded,
        string? orderResponse,
        string? message)
    {
        if (succeeded)
            return "The engine accepted the order or the bridge recorded the update.";

        string resp = (orderResponse ?? string.Empty).Trim();
        if (resp.Equals("Timeout", StringComparison.OrdinalIgnoreCase) ||
            resp.Equals("PendingUnverified", StringComparison.OrdinalIgnoreCase) ||
            resp.Equals("TimeoutPendingVerification", StringComparison.OrdinalIgnoreCase))
            return "Unverified. The receipt timed out or the result is still unknown. Check the latest game state before acting. Do not resend automatically.";

        string msg = (message ?? string.Empty).Trim();
        if (msg.Contains("Missing required", StringComparison.OrdinalIgnoreCase))
        {
            string keysProvided = parameters != null && parameters.Count > 0
                ? string.Join(", ", parameters.Keys)
                : "(none)";
            return $"Not executed. {msg} Supplied keys [{keysProvided}]. Check the required parameter names.";
        }

        if (msg.Contains("Pathfinding failed", StringComparison.OrdinalIgnoreCase))
            return $"Not executed. {msg} Check tile access, sea travel and the turn limit.";

        if (msg.Contains("not found", StringComparison.OrdinalIgnoreCase))
            return $"Not executed. {msg} The target may have merged, been destroyed or changed IDs.";

        return $"Not executed. {resp} | {msg}";
    }

    public static FormattedActionSummary FormatTelegram(DiplomaticTelegramDto tg)
    {
        string targetStr = tg.IsPublicBroadcast || tg.RecipientEmpireIndex < 0
            ? "Broadcast"
            : $"To E{tg.RecipientEmpireIndex}";
        string text = !string.IsNullOrWhiteSpace(tg.Subject)
            ? $"{tg.Subject} - {tg.Message}"
            : tg.Message;
        return new FormattedActionSummary(
            "Telegram",
            Color.FromArgb(255, 241, 118),
            $"{targetStr}: {Truncate(text, 34)}",
            ActionOutcomeKind.Succeeded,
            "✓ Sent");
    }

    public static (ActionOutcomeKind, string) ClassifyOutcome(bool succeeded, string? orderResponse)
    {
        if (succeeded)
            return (ActionOutcomeKind.Succeeded, "✓ Success");

        string resp = (orderResponse ?? string.Empty).Trim();
        if (resp.Equals("Timeout", StringComparison.OrdinalIgnoreCase) ||
            resp.Equals("PendingUnverified", StringComparison.OrdinalIgnoreCase) ||
            resp.Equals("TimeoutPendingVerification", StringComparison.OrdinalIgnoreCase))
            return (ActionOutcomeKind.PendingVerification, "? Unverified");

        return (ActionOutcomeKind.Failed, "✗ Failed");
    }

    private static string ShortenError(string message)
    {
        string m = message.Trim();
        int idx = m.IndexOf("Missing required", StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            int q1 = m.IndexOf('\'', idx);
            int q2 = q1 >= 0 ? m.IndexOf('\'', q1 + 1) : -1;
            if (q1 >= 0 && q2 > q1)
                return $"Missing {m.Substring(q1 + 1, q2 - q1 - 1)}";
            return "Missing parameter";
        }

        if (m.Contains("Pathfinding failed", StringComparison.OrdinalIgnoreCase))
            return "No path";
        if (m.Contains("not found", StringComparison.OrdinalIgnoreCase))
            return "Target not found";
        if (m.Contains("Invalid", StringComparison.OrdinalIgnoreCase))
            return "Invalid order";
        if (m.Contains("Stale turn", StringComparison.OrdinalIgnoreCase))
            return "Turn expired";

        return Truncate(m, 18);
    }

    private static string FormatTileSuffix(Dictionary<string, string> p)
    {
        string tile = FormatTileOnly(p);
        return string.IsNullOrEmpty(tile) ? string.Empty : $" at {tile}";
    }

    private static string FormatTileOnly(Dictionary<string, string> p)
    {
        string[] keys = { "tileIndex", "targetTileIndex", "targetTile", "destinationTileIndex", "destinationTile" };
        foreach (string k in keys)
        {
            if (p.TryGetValue(k, out string? t) && !string.IsNullOrWhiteSpace(t))
            {
                if (int.TryParse(t.Trim(), out int idx) && idx < 0)
                    continue;
                return $"tile #{t.Trim()}";
            }
        }
        if (p.TryGetValue("column", out string? c) && p.TryGetValue("row", out string? r))
            return $"({c.Trim()},{r.Trim()})";
        return string.Empty;
    }

    private static string Get(Dictionary<string, string> p, string key, string fallback = "?")
    {
        return p.TryGetValue(key, out string? v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : fallback;
    }

    private static string GetAny(Dictionary<string, string> p, params string[] keys)
    {
        foreach (string k in keys)
        {
            if (p.TryGetValue(k, out string? v) && !string.IsNullOrWhiteSpace(v))
                return v.Trim();
        }
        return "?";
    }

    private static string CleanIdentifier(string s)
    {
        return s.Replace('_', ' ').Trim();
    }

    public static string Truncate(string? text, int maxChars)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        string singleLine = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        while (singleLine.Contains("  ", StringComparison.Ordinal))
            singleLine = singleLine.Replace("  ", " ", StringComparison.Ordinal);
        return singleLine.Length <= maxChars ? singleLine : singleLine[..(maxChars - 1)] + "…";
    }
}
