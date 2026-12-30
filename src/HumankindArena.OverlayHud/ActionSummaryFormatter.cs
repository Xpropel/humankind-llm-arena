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
/// errors into concise Chinese spectator summaries and detailed diagnostics.
/// </summary>
public static class ActionSummaryFormatter
{
    private static readonly Dictionary<string, string> KnownCultures = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DefaultTribe"] = "游牧部落",
        ["Assyria"] = "亚述",
        ["Babylon"] = "巴比伦",
        ["Egypt"] = "古埃及",
        ["EgyptianKingdom"] = "古埃及",
        ["Harappans"] = "哈拉帕",
        ["HarappanCivilization"] = "哈拉帕",
        ["Hittites"] = "赫梯",
        ["HittiteEmpire"] = "赫梯",
        ["Mycenaeans"] = "迈锡尼",
        ["MycenaeanCivilization"] = "迈锡尼",
        ["Nubians"] = "努比亚",
        ["Nubia"] = "努比亚",
        ["Olmecs"] = "奥尔梅克",
        ["OlmecCivilization"] = "奥尔梅克",
        ["Phoenicians"] = "腓尼基",
        ["Phoenicia"] = "腓尼基",
        ["Zhou"] = "周朝",
        ["ZhouChina"] = "周朝",
        ["Aksumites"] = "阿克苏姆",
        ["Carthaginians"] = "迦太基",
        ["Celts"] = "凯尔特",
        ["Goths"] = "哥特",
        ["Greeks"] = "希腊",
        ["Huns"] = "匈人",
        ["Mauryans"] = "孔雀王朝",
        ["Maya"] = "玛雅",
        ["Persians"] = "波斯",
        ["Romans"] = "罗马",
        ["Aztecs"] = "阿兹特克",
        ["Byzantines"] = "拜占庭",
        ["English"] = "英格兰",
        ["Franks"] = "法兰克",
        ["Ghanaians"] = "加纳",
        ["Khmer"] = "高棉",
        ["Mongols"] = "蒙古",
        ["Norsemen"] = "诺斯",
        ["Teutons"] = "条顿",
        ["Umayyads"] = "倭马亚",
        ["Dutch"] = "荷兰",
        ["EdoJapanese"] = "江户日本",
        ["Haudenosaunee"] = "易洛魁",
        ["Joseon"] = "朝鲜",
        ["Ming"] = "明朝",
        ["Mughals"] = "莫卧儿",
        ["Ottomans"] = "奥斯曼",
        ["Poles"] = "波兰",
        ["Spanish"] = "西班牙",
        ["Venetians"] = "威尼斯",
        ["AustroHungarians"] = "奥匈",
        ["British"] = "大英",
        ["French"] = "法兰西",
        ["Germans"] = "德意志",
        ["Italians"] = "意大利",
        ["Mexicans"] = "墨西哥",
        ["PersiansIndustrial"] = "波斯",
        ["Russians"] = "俄罗斯",
        ["Siamese"] = "暹罗",
        ["Zulu"] = "祖鲁",
        ["Americans"] = "美国",
        ["Australians"] = "澳大利亚",
        ["Brazilians"] = "巴西",
        ["Chinese"] = "中国",
        ["EgyptiansContemporary"] = "现代埃及",
        ["Indians"] = "印度",
        ["Japanese"] = "日本",
        ["Soviets"] = "苏联",
        ["Swedes"] = "瑞典",
        ["Turks"] = "土耳其"
    };

    private static readonly Dictionary<string, string> KnownTechs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Domestication"] = "驯化",
        ["Carpentry"] = "木工",
        ["Calendar"] = "历法",
        ["Fishing"] = "捕鱼",
        ["Pottery"] = "制陶",
        ["CityDefense"] = "城防",
        ["BronzeWorking"] = "青铜锻造",
        ["Sailing"] = "航海",
        ["Masonry"] = "石工",
        ["Irrigation"] = "灌溉",
        ["Writing"] = "文字",
        ["Wheel"] = "车轮",
        ["Astrology"] = "占星",
        ["TradeExpeditions"] = "贸易远征",
        ["HorsebackRiding"] = "骑术",
        ["StandingArmy"] = "常备军",
        ["Philosophy"] = "哲学",
        ["OrganizedWarfare"] = "建制战争",
        ["IronWorking"] = "铁器锻造",
        ["Fortifications"] = "防御工事"
    };

    private static readonly Dictionary<string, string> KnownConstructibles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Food"] = "农耕区",
        ["Industry"] = "制造区",
        ["Money"] = "商业区",
        ["Science"] = "科研区",
        ["Common_Tribesmen"] = "部落民",
        ["LandUnit_Era0_Common_Tribesmen"] = "部落民",
        ["ConstructibleAction_CampRelocationCenter"] = "迁营中心"
    };

    private static readonly Dictionary<string, string> KnownDiplomaticActions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DeclareSurpriseWar"] = "发动突袭战争",
        ["DeclareFormalWar"] = "正式宣战",
        ["ProposeWhitePeace"] = "提议无条件和平",
        ["AcceptWhitePeace"] = "接受白和平",
        ["RefuseWhitePeace"] = "拒绝白和平",
        ["ProposeToSurrender"] = "提出投降条款",
        ["AcceptSurrender"] = "接受投降",
        ["RefuseSurrender"] = "拒绝投降",
        ["ProposeNonAggressionPact"] = "提议互不侵犯",
        ["AcceptNonAggressionPact"] = "签署互不侵犯",
        ["ProposeAlliance"] = "提议结盟",
        ["AcceptAlliance"] = "缔结同盟",
        ["BreakAlliance"] = "解除同盟",
        ["ProposeOpenBorders"] = "提议开放边境",
        ["AcceptOpenBorders"] = "同意开放边境",
        ["ProposeTradeAllResources"] = "提议全面通商",
        ["AcceptTradeAllResources"] = "签署全面通商",
        ["ProposeTradeLuxuries"] = "提议奢侈品贸易",
        ["ProposeTradeStrategics"] = "提议战略资源贸易",
        ["ProposeSharedMaps"] = "提议共享地图",
        ["OfferGift"] = "赠送外交礼物",
        ["Insult"] = "外交羞辱",
        ["Praise"] = "外交赞美"
    };

    private static readonly Regex PrefixRegex = new(
        @"^(Civilization_Era\d+_|Technology_Era\d+_|LandUnit_Era\d+_|NavalUnit_Era\d+_|AirUnit_Era\d+_|Unit_Era\d+_|Extension_Base_|Extension_Era\d+_|District_Era\d+_|Improvement_Era\d+_|Improvement_|Constructible_|Civic_Era\d+_|Civic_|Tenet_|ArtificialWonder_|SharedProject_)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string FormatFactionDisplay(string? factionName, string? localizedName, int? eraIndex)
    {
        if (!string.IsNullOrWhiteSpace(localizedName) &&
            !localizedName.StartsWith("%", StringComparison.Ordinal) &&
            !localizedName.Contains("Civilization_", StringComparison.OrdinalIgnoreCase))
        {
            return localizedName.Trim();
        }

        if (string.IsNullOrWhiteSpace(factionName))
            return eraIndex is >=0 ? $"时代 {eraIndex} · 文化未显示" : "文化未显示";

        string shortKey = PrefixRegex.Replace(factionName.Trim(), string.Empty);
        if (KnownCultures.TryGetValue(shortKey, out string? cn))
            return cn;

        return CleanIdentifier(shortKey);
    }

    public static string FormatEntityName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "?";
        string trimmed = raw.Trim();
        if (KnownConstructibles.TryGetValue(trimmed, out string? cnFull))
            return cnFull;

        string shortKey = PrefixRegex.Replace(trimmed, string.Empty);
        if (KnownCultures.TryGetValue(shortKey, out string? cnCulture))
            return $"{cnCulture}({shortKey})";
        if (KnownTechs.TryGetValue(shortKey, out string? cnTech))
            return $"{cnTech}({shortKey})";
        if (KnownConstructibles.TryGetValue(shortKey, out string? cnItem))
            return $"{cnItem}({shortKey})";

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
                tag = "事件";
                color = Color.FromArgb(206, 147, 216);
                desc = $"叙事抉择 事件#{GetAny(p, "eventGuid", "narrativeEventGuid", "guid")} → 选项{GetAny(p, "choiceIndex", "choice", "optionIndex")}";
                break;

            case "resolve_osmosis_event":
                tag = "渗透";
                color = Color.FromArgb(206, 147, 216);
                desc = $"文化渗透 #{Get(p, "eventIndex")} ({Get(p, "decision", "purchase")})";
                break;

            // Family 2: Culture, Tech, Civics, Religion, Wonders
            case "evolve_culture":
                tag = "文化";
                color = Color.FromArgb(255, 213, 79);
                string cult = GetAny(p, "factionName", "cultureName", "nextFactionName", "culture");
                desc = $"演进文化 → {FormatEntityName(cult)}";
                break;

            case "transcend_culture":
                tag = "文化";
                color = Color.FromArgb(255, 213, 79);
                desc = "文化超越 (保留当前文明进入新时代)";
                break;

            case "adopt_culture":
                tag = "文化";
                color = Color.FromArgb(255, 213, 79);
                string adoptCult = GetAny(p, "factionName", "cultureName", "nextFactionName", "culture");
                desc = $"暂选文化 → {FormatEntityName(adoptCult)}";
                break;

            case "confirm_culture_change":
                tag = "文化";
                color = Color.FromArgb(255, 213, 79);
                desc = "确认文化演进";
                break;

            case "cancel_culture_change":
                tag = "文化";
                color = Color.FromArgb(255, 213, 79);
                desc = $"取消文化演进 ({FormatEntityName(Get(p, "expectedCulture"))})";
                break;

            case "enqueue_technology":
                tag = "科技";
                color = Color.FromArgb(79, 195, 247);
                desc = $"研发科技 → {FormatEntityName(GetAny(p, "technologyName", "techName", "technology"))}";
                break;

            case "remove_technology":
                tag = "科技";
                color = Color.FromArgb(79, 195, 247);
                desc = $"取消科技 → {FormatEntityName(GetAny(p, "technologyName", "techName"))}";
                break;

            case "activate_civic":
                tag = "政体";
                color = Color.FromArgb(179, 157, 219);
                desc = $"颁布政体 {FormatEntityName(GetAny(p, "civicName", "civic"))} (选项{GetAny(p, "choiceIndex", "choice")})";
                break;

            case "cancel_civic":
                tag = "政体";
                color = Color.FromArgb(179, 157, 219);
                desc = $"取消政体 {FormatEntityName(GetAny(p, "civicName", "civic"))}";
                break;

            case "choose_religious_tenet":
                tag = "宗教";
                color = Color.FromArgb(255, 224, 130);
                desc = $"选择教义 → {FormatEntityName(Get(p, "tenetName"))}";
                break;

            case "change_state_religion":
                tag = "宗教";
                color = Color.FromArgb(255, 224, 130);
                desc = $"切换国教 → 宗教#{Get(p, "religionIndex")}";
                break;

            case "claim_wonder":
                tag = "奇观";
                color = Color.FromArgb(255, 183, 77);
                desc = $"宣称奇观 → {FormatEntityName(Get(p, "wonderName"))}";
                break;

            case "use_affinity_ability":
                tag = "特性";
                color = Color.FromArgb(255, 213, 79);
                desc = $"释放文化特性技能 ({Get(p, "ability")})";
                break;

            // Family 3: Settlements & Economy
            case "found_outpost":
                tag = "前哨";
                color = Color.FromArgb(129, 199, 132);
                string tileSuffix = FormatTileSuffix(p);
                string armyStr = GetAny(p, "armyGuid", "unitArmyGuid");
                string terrHint = GetAny(p, "territoryIndex", "territoryId");
                string whereHint = !string.IsNullOrEmpty(tileSuffix)
                    ? tileSuffix
                    : (terrHint != "?" ? $" 领土#{terrHint}" : string.Empty);
                bool asCity = Get(p, "convertIntoCity", "false").Equals("true", StringComparison.OrdinalIgnoreCase);
                desc = asCity
                    ? $"建城 军#{armyStr}{whereHint}"
                    : $"建立前哨 军#{armyStr}{whereHint}";
                break;

            case "evolve_outpost_to_city":
                tag = "建城";
                color = Color.FromArgb(102, 187, 106);
                desc = $"前哨升格为城市 据点#{Get(p, "settlementGuid")}";
                break;

            case "attach_territory_to_city":
                tag = "领土";
                color = Color.FromArgb(129, 199, 132);
                string campId = GetAny(p, "campSettlementGuid", "outpostGuid");
                string cityId = GetAny(p, "citySettlementGuid", "settlementGuid", "cityGuid");
                desc = campId != "?"
                    ? $"并入领土 前哨#{campId} → 城#{cityId}"
                    : $"并入领土#{GetAny(p, "territoryIndex", "territoryId")} → 城#{cityId}";
                break;

            case "detach_territory_from_city":
                tag = "领土";
                color = Color.FromArgb(129, 199, 132);
                desc = $"剥离领土#{Get(p, "territoryIndex")} (城#{GetAny(p, "citySettlementGuid", "settlementGuid")})";
                break;

            case "enqueue_construction":
                tag = "建造";
                color = Color.FromArgb(255, 171, 145);
                string item = GetAny(p, "constructibleName", "constructionName", "itemName", "buildingName", "unitName");
                string cityRef = GetAny(p, "settlementGuid", "citySettlementGuid", "cityGuid");
                desc = $"建造 {FormatEntityName(item)} (城#{cityRef}{FormatTileSuffix(p)})";
                break;

            case "leave_shared_project":
                tag = "工程";
                color = Color.FromArgb(255, 171, 145);
                desc = $"退出参建 {FormatEntityName(Get(p, "constructibleName"))} (城#{Get(p, "settlementGuid")})";
                break;

            case "participate_shared_project":
                tag = "工程";
                color = Color.FromArgb(255, 171, 145);
                desc = $"参与联合工程 {FormatEntityName(GetAny(p, "constructibleName", "constructionName"))} (城#{Get(p, "settlementGuid")})";
                break;

            case "rename_simulation_entity":
                tag = "改名";
                color = Color.FromArgb(255, 171, 145);
                desc = $"修改实体 #{Get(p, "entityGuid")} 的名称";
                break;

            case "remove_settlement_improvement":
                tag = "城市";
                color = Color.FromArgb(255, 171, 145);
                desc = $"拆除 {FormatEntityName(Get(p, "improvementName"))} (城#{Get(p, "settlementGuid")})";
                break;

            case "remove_construction":
                tag = "建造";
                color = Color.FromArgb(255, 171, 145);
                desc = $"取消队列#{Get(p, "constructionIndex")} (城#{Get(p, "settlementGuid")})";
                break;

            case "buyout_construction":
                tag = "买断";
                color = Color.FromArgb(255, 213, 79);
                desc = $"买断建造 城#{Get(p, "settlementGuid")} ({Get(p, "currency", "Money")})";
                break;

            case "adjust_workplace_population":
                tag = "人口";
                color = Color.FromArgb(165, 214, 167);
                desc = $"调整岗位 {GetAny(p, "workplace", "domain")} ({GetAny(p, "delta", "quantity")}) 城#{Get(p, "settlementGuid")}";
                break;

            case "invest_resource_deposit":
                tag = "资源";
                color = Color.FromArgb(165, 214, 167);
                desc = $"开发资源点#{Get(p, "depositIndex")}";
                break;

            case "buyout_available_construction":
                tag = "前哨";
                color = Color.FromArgb(165, 214, 167);
                desc = $"前哨影响力买断 {Get(p, "constructibleName")} 聚落#{Get(p, "settlementGuid")}";
                break;

            // Family 4: Movement & Armies
            case "move_army":
                tag = "行军";
                color = Color.FromArgb(128, 222, 234);
                string dest = FormatTileOnly(p);
                desc = $"行军 军#{Get(p, "armyGuid")} → {(string.IsNullOrEmpty(dest) ? "?" : dest)}";
                break;

            case "toggle_auto_explore":
                tag = "探索";
                color = Color.FromArgb(77, 208, 225);
                bool on = !Get(p, "enabled", "true").Equals("false", StringComparison.OrdinalIgnoreCase);
                desc = $"军#{Get(p, "armyGuid")} {(on ? "开启" : "关闭")}自动探索";
                break;

            case "cancel_army_movement":
                tag = "行军";
                color = Color.FromArgb(128, 222, 234);
                desc = $"停止行军 军#{Get(p, "armyGuid")}";
                break;

            case "ransack_tile":
                tag = "劫掠";
                color = Color.FromArgb(255, 138, 101);
                desc = $"劫掠地块 军#{Get(p, "armyGuid")}{FormatTileSuffix(p)}";
                break;

            case "split_army":
                tag = "编组";
                color = Color.FromArgb(128, 222, 234);
                desc = $"拆分军#{Get(p, "armyGuid")} → {FormatTileOnly(p)}";
                break;

            case "transfer_units":
                tag = "调兵";
                color = Color.FromArgb(128, 222, 234);
                desc = $"调遣单位 军#{Get(p, "sourceArmyGuid")} → 军#{Get(p, "targetArmyGuid")}";
                break;

            case "upgrade_units":
                tag = "升级";
                color = Color.FromArgb(128, 222, 234);
                desc = $"升级单位 实体#{Get(p, "entityGuid")}";
                break;

            case "heal_units":
                tag = "休整";
                color = Color.FromArgb(129, 199, 132);
                desc = $"休整治疗 实体#{Get(p, "entityGuid")}";
                break;

            case "disband_army":
                tag = "解散";
                color = Color.FromArgb(189, 189, 189);
                desc = $"解散军队 军#{Get(p, "armyGuid")}";
                break;

            // Family 5: Option A Combat
            case "attack_target":
                tag = "进攻";
                color = Color.FromArgb(239, 83, 80);
                desc = $"发起进攻 军#{GetAny(p, "attackerArmyGuid", "armyGuid")} → 目标#{GetAny(p, "targetGuid", "defenderGuid")}";
                break;

            case "reinforce_battle":
                tag = "增援";
                color = Color.FromArgb(239, 83, 80);
                desc = $"增援战场 军#{Get(p, "armyGuid")} → 战#{Get(p, "battleGuid")}";
                break;

            case "confirm_battle":
                tag = "开战";
                color = Color.FromArgb(239, 83, 80);
                desc = $"确认进入战场 战#{Get(p, "battleGuid")}";
                break;

            case "instant_resolve_battle":
                tag = "决战";
                color = Color.FromArgb(239, 83, 80);
                desc = $"即时决算战斗 战#{Get(p, "battleGuid")}";
                break;

            case "set_battle_ai_control":
                tag = "委派";
                color = Color.FromArgb(255, 112, 67);
                desc = $"设置战场 AI 托管 ({Get(p, "enabled")}) 战#{Get(p, "battleGuid")}";
                break;

            case "retreat_battle":
                tag = "撤退";
                color = Color.FromArgb(255, 167, 38);
                desc = $"战场撤退 战#{Get(p, "battleGuid")}";
                break;

            case "manage_siege":
                tag = "围城";
                color = Color.FromArgb(239, 83, 80);
                desc = $"围城决策 ({Get(p, "decision")}) 战#{Get(p, "battleGuid")}";
                break;

            case "acknowledge_battle_result":
                tag = "战果";
                color = Color.FromArgb(255, 138, 128);
                desc = $"确认战果 战#{Get(p, "battleGuid")}";
                break;

            case "missile_strike":
                tag = "导弹";
                color = Color.FromArgb(255, 112, 67);
                desc = $"导弹打击 编队#{Get(p, "squadronGuid")} 单位#{Get(p, "unitGuid")}{FormatTileSuffix(p)}";
                break;

            case "nuclear_strike":
                tag = "核打击";
                color = Color.FromArgb(239, 83, 80);
                desc = $"核打击 编队#{Get(p, "squadronGuid")} 单位#{Get(p, "unitGuid")}{FormatTileSuffix(p)}";
                break;

            // Family 6: Diplomacy
            case "diplomatic_action":
                tag = "外交";
                color = Color.FromArgb(244, 143, 177);
                string dipAct = Get(p, "action");
                string cnDip = KnownDiplomaticActions.TryGetValue(dipAct, out string? mapped) ? mapped : dipAct;
                desc = $"对 E{GetAny(p, "otherEmpireIndex", "targetEmpireIndex")} {cnDip}";
                break;

            case "grievance_action":
                tag = "宿怨";
                color = Color.FromArgb(244, 143, 177);
                desc = $"对 E{Get(p, "otherEmpireIndex")} 宿怨行动 ({Get(p, "action")})";
                break;

            case "grievance_action_batch":
                tag = "宿怨";
                color = Color.FromArgb(244, 143, 177);
                desc = $"对 E{Get(p, "otherEmpireIndex")} 批量宿怨 ({Get(p, "action")}) [{Get(p, "grievanceIds")}]";
                break;

            case "configure_surrender_terms":
                tag = "和谈";
                color = Color.FromArgb(244, 143, 177);
                desc = $"向 E{Get(p, "otherEmpireIndex")} 拟定投降条款";
                break;

            case "trade_resource":
                tag = "贸易";
                color = Color.FromArgb(255, 213, 79);
                string resName = p.ContainsKey("buyAllCategory") ? Get(p, "buyAllCategory") : Get(p, "resourceType");
                desc = $"与 E{Get(p, "otherEmpireIndex")} 交易 {resName}";
                break;

            case "patronize_minor":
                tag = "城邦";
                color = Color.FromArgb(144, 202, 249);
                desc = $"资助独立城邦#{Get(p, "minorEmpireIndex")} ({Get(p, "currency")})";
                break;

            case "minor_treaty":
                tag = "城邦";
                color = Color.FromArgb(144, 202, 249);
                desc = $"城邦#{Get(p, "minorEmpireIndex")} 签约 {Get(p, "treaty")}";
                break;

            case "rent_mercenary_army":
                tag = "佣兵";
                color = Color.FromArgb(255, 138, 101);
                desc = $"雇佣独立军团 军#{Get(p, "armyGuid")}";
                break;

            case "vote_congress":
                tag = "议会";
                color = Color.FromArgb(179, 157, 219);
                desc = $"国际议会投票 ({Get(p, "action")})";
                break;

            // Family 7: Telegrams & Scratchpad
            case "send_diplomatic_telegram":
                tag = "电报";
                color = Color.FromArgb(255, 241, 118);
                string rec = GetAny(p, "recipientEmpireIndex", "targetEmpireIndex");
                string targetStr = rec is "-1" or "?" ? "全体广播" : $"致E{rec}";
                string subj = Get(p, "subject", string.Empty);
                string body = Get(p, "message", string.Empty);
                string preview = !string.IsNullOrEmpty(subj) ? subj : body;
                desc = $"{targetStr}: {Truncate(preview, 32)}";
                break;

            case "update_strategic_scratchpad":
                tag = "备忘";
                color = Color.FromArgb(144, 164, 174);
                string note = Get(p, "turnNote", string.Empty);
                if (string.IsNullOrWhiteSpace(note)) note = Get(p, "strategicGoals", string.Empty);
                desc = string.IsNullOrWhiteSpace(note)
                    ? "更新长期战略备忘录"
                    : $"记录战略备忘: {Truncate(note, 34)}";
                break;

            case "end_turn":
                tag = "回合";
                color = Color.FromArgb(129, 199, 132);
                desc = "提交结束回合";
                break;

            default:
                tag = "指令";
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
            return "已执行生效（引擎校验通过或桥接层写入成功）。";

        string resp = (orderResponse ?? string.Empty).Trim();
        if (resp.Equals("Timeout", StringComparison.OrdinalIgnoreCase) ||
            resp.Equals("PendingUnverified", StringComparison.OrdinalIgnoreCase) ||
            resp.Equals("TimeoutPendingVerification", StringComparison.OrdinalIgnoreCase))
            return "【待核验】等待桥接票据回执超时或结果未证实，无法仅凭超时确认指令是否已在游戏主线程生效；请以刷新后的真实状态核验为准，切勿自动重发。";

        string msg = (message ?? string.Empty).Trim();
        if (msg.Contains("Missing required", StringComparison.OrdinalIgnoreCase))
        {
            string keysProvided = parameters != null && parameters.Count > 0
                ? string.Join(", ", parameters.Keys)
                : "(无参数)";
            return $"【未执行】参数校验拦截：{msg}。模型实际传入键名: [{keysProvided}]（属于参数名猜错或遗漏必需键，该条指令未送入游戏沙盒）。";
        }

        if (msg.Contains("Pathfinding failed", StringComparison.OrdinalIgnoreCase))
            return $"【未执行】游戏寻路引擎拒绝：{msg}（目标地块不可达、跨海未解锁或超出最大回合步数）。";

        if (msg.Contains("not found", StringComparison.OrdinalIgnoreCase))
            return $"【未执行】目标实体不存在：{msg}（可能单位已阵亡、合并或 GUID 过时）。";

        return $"【未执行】状态={resp} | 原因={msg}";
    }

    public static FormattedActionSummary FormatTelegram(DiplomaticTelegramDto tg)
    {
        string targetStr = tg.IsPublicBroadcast || tg.RecipientEmpireIndex < 0
            ? "全体广播"
            : $"致E{tg.RecipientEmpireIndex}";
        string text = !string.IsNullOrWhiteSpace(tg.Subject)
            ? $"{tg.Subject} - {tg.Message}"
            : tg.Message;
        return new FormattedActionSummary(
            "电报",
            Color.FromArgb(255, 241, 118),
            $"{targetStr}: {Truncate(text, 34)}",
            ActionOutcomeKind.Succeeded,
            "✓已发");
    }

    public static (ActionOutcomeKind, string) ClassifyOutcome(bool succeeded, string? orderResponse)
    {
        if (succeeded)
            return (ActionOutcomeKind.Succeeded, "✓成功");

        string resp = (orderResponse ?? string.Empty).Trim();
        if (resp.Equals("Timeout", StringComparison.OrdinalIgnoreCase) ||
            resp.Equals("PendingUnverified", StringComparison.OrdinalIgnoreCase) ||
            resp.Equals("TimeoutPendingVerification", StringComparison.OrdinalIgnoreCase))
            return (ActionOutcomeKind.PendingVerification, "?待核验");

        return (ActionOutcomeKind.Failed, "✗失败");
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
                return $"缺参数{m.Substring(q1 + 1, q2 - q1 - 1)}";
            return "缺必需参数";
        }

        if (m.Contains("Pathfinding failed", StringComparison.OrdinalIgnoreCase))
            return "寻路不可达";
        if (m.Contains("not found", StringComparison.OrdinalIgnoreCase))
            return "目标不存在";
        if (m.Contains("Invalid", StringComparison.OrdinalIgnoreCase))
            return "引擎拒绝";
        if (m.Contains("Stale turn", StringComparison.OrdinalIgnoreCase))
            return "回合已过期";

        return Truncate(m, 18);
    }

    private static string FormatTileSuffix(Dictionary<string, string> p)
    {
        string tile = FormatTileOnly(p);
        return string.IsNullOrEmpty(tile) ? string.Empty : $" @{tile}";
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
                return $"格#{t.Trim()}";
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
