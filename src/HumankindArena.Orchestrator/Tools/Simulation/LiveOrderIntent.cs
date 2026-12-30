using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Keep the distinction between omission, a valid zero and a malformed argument until
/// the player has made an unambiguous selection. Dispatch still requires live validation.
/// </summary>
internal static class LiveOrderIntent
{
    internal static string? Check(string action, Dictionary<string,string> args, EmpireCompleteHumanView view)
    {
        string Value(string key)=>(args.GetValueOrDefault(key) ?? "").Trim().ToLowerInvariant();
        bool Id(string key)=>ulong.TryParse(Value(key), NumberStyles.None, CultureInfo.InvariantCulture,out ulong id) && id>0;
        bool Number(string key,int min=0,int max=int.MaxValue)=>
            ToolSessionContext.TryParseOptionalInt(args,key) is int n && n>=min && n<=max;
        bool Switch(string key)=>bool.TryParse(Value(key),out _);
        bool Tier(string key)=>Value(key) is "none" or "low" or "medium" or "high";
        string op=Value("op");
        switch (action)
        {
            case "move_army":
            case "attack":
            case "auto_explore":
                if (!Id("armyId") || !view.Military.OwnArmies.Any(a =>
                    a.ArmyGuid==ulong.Parse(Value("armyId"),CultureInfo.InvariantCulture)))
                    return "ERROR [InvalidArmy]: Choose the exact armyId from your own military panel.";
                if (action=="attack" && args.ContainsKey("targetId") && !Id("targetId"))
                    return "ERROR [InvalidTarget]: Specify an exact targetId from the current visible army or district.";
                if (action=="auto_explore" && !Switch("enabled"))
                    return "ERROR [ExploreSettingRequired]: Explicitly set enabled to true or false.";
                break;
            case "city_buyout":
            case "city_workers":
            case "city_admin":
            case "attach_outpost":
            case "detach_territory":
            case "upgrade_outpost":
            case "develop_deposit":
            case "change_unit_spawn_position":
                return SettlementOrderSelection.Check(action,args,view);
            case "trade_buy":
                return Trade(args,op);
            case "minor_action":
                if (!Number("minorId",0,byte.MaxValue))
                    return "ERROR [MissingMinorId]: Choose a minorId from the diplomacy panel.";
                switch (op)
                {
                    case "patronize":
                        if (!Tier("level") || Value("currency") is not ("money" or "influence"))
                            return "ERROR [InvestmentRequired]: Select Money or Influence and explicitly set level to None, Low, Medium or High.";
                        break;
                    case "rent_army":
                        if (!Id("armyId"))return "ERROR [MercenaryArmyNotFound]: Select one rentable armyId from this people.";
                        break;
                    case "treaty":
                        if (!EmpirePreviewChecks.ValidMinorTreatyName(view.Diplomacy?.MinorTreatyNames,Value("treaty")))
                            return "ERROR [MinorTreatyRequired]: Choose a named treaty for the selected people.";
                        break;
                    case "give_camp":
                        if (!Id("outpostId") || !Id("armyId"))
                            return "ERROR [CampRequired]: Select an owned outpost and the visible requesting armyId of that people.";
                        break;
                    default: return "ERROR [InvalidMinorOp]: Choose patronize, treaty, rent_army or give_camp.";
                }
                break;
            case "consulate_action":
                if (op=="agreement" && (!Number("empireId") || Value("agreement")=="" || args.ContainsKey("territoryId") ||
                        Value("action") is not ("propose" or "accept" or "counter" or "refuse" or "cancel")))
                    return "ERROR [AgreementAction]: Explicitly choose a partner, agreement and action from the diplomacy panel.";
                if (op=="leverage" && (!Number("empireId") || Value("action")=="" || args.ContainsKey("agreement") ||
                    args.ContainsKey("territoryId")) || op=="demilitarize" && (!Number("territoryId") ||
                    args.ContainsKey("empireId") || args.ContainsKey("action") || args.ContainsKey("agreement")))
                    return "ERROR [ConsulateChoice]: Select the parameters for exactly one available action.";
                break;
            case "surrender_terms":
                if (op=="" || args.ContainsKey("includeMoney") || args.ContainsKey("moneyRetribution") || new[]{"territories","demands","vassalize"}.Any(k=>args.ContainsKey(k) && Value(k)==""))
                    return "ERROR [InvalidTerms]: Choose an operation. Omit unused arguments.";
                break;
            case "congress_action":
                if (VoteBinding.Current(view.Meta))
                {
                    bool Shape(params string[] names)=>args.Count==names.Length+1 && names.All(args.ContainsKey);
                    bool match=op switch
                    {
                        "vote_civic" or "contribute_consensus"=>Shape("choice"),
                        "start_civic_vote"=>Shape("civic"),
                        "vote_crisis"=>Shape("crisisId","side"),
                        "bribe_crisis"=>Shape("crisisId","empireId","bribeCount"),
                        "bribe_civic"=>Shape("empireId","bribeCount"),
                        _=>false
                    };
                    if (!match)return "ERROR [CongressSelectionRequired]: Use only the arguments for the selected instruction.";
                    if (op is "vote_crisis" or "bribe_crisis")
                    {
                        var key=args["crisisId"]?.Trim();
                        if (string.IsNullOrEmpty(key) || view.Diplomacy?.InternationalCongress?.ActiveCrisisVotes?.Count(c=>
                            VoteBinding.Selector(view.Meta,c)==key)!=1)
                            return "ERROR [CongressSelectionRequired]: Copy one complete crisisId from your current diplomacy panel.";
                    }
                }
                if ((op=="vote_civic" && !Number("choice")) ||
                    (op=="contribute_consensus" && !Number("choice")) ||
                    (op is "vote_crisis" or "bribe_crisis" && !VoteBinding.Current(view.Meta) && !Number("crisisId")) ||
                    (op=="vote_crisis" && Value("side") is not ("targeted" or "declarator")) ||
                    (op is "bribe_civic" or "bribe_crisis" && (!Number("empireId") ||
                       !Number("bribeCount",1))) ||
                    (op=="start_civic_vote" && Value("civic")==""))
                    return "ERROR [CongressSelectionRequired]: Select the current vote, choice, side or recipient as required by this operation.";
                break;
        }
        return null;
    }

    internal static string? Trade(Dictionary<string,string> args,string op)
    {
        if (op is not ("buy" or "reduce"))
            return "ERROR [TradeOperationRequired] Explicitly choose op=buy or reduce.";
        if (!int.TryParse(args.GetValueOrDefault("empireId")?.Trim(),NumberStyles.None,
                CultureInfo.InvariantCulture,out _))
            return "ERROR [MissingEmpireId] Select one listed seller using empireId.";

        bool Only(params string[] names) => args.Keys.All(key=>key is "op" or "empireId" ||
            names.Contains(key,StringComparer.Ordinal));
        bool Yes(string name)=>bool.TryParse(args.GetValueOrDefault(name),out var flag) && flag;
        bool PositiveCount()=>int.TryParse(args.GetValueOrDefault("count")?.Trim(),NumberStyles.None,
            CultureInfo.InvariantCulture,out int count) && count>0;
        string resource=(args.GetValueOrDefault("resource") ?? "").Trim();
        bool Single()=>resource.Length>0 && !resource.Contains(',') &&
            resource.ToLowerInvariant() is not ("luxury" or "strategic");

        if (op=="reduce")
            return Only("resource","count") && Single() &&
                int.TryParse(args.GetValueOrDefault("count")?.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out _) ? null :
                "ERROR [TradeReduction] Select one resource and a smaller TOTAL to keep. Zero ends this license.";
        if (args.ContainsKey("category"))
            return Only("category") && args["category"]?.Trim().ToLowerInvariant() is "luxury" or "strategic" ? null :
                "ERROR [TradeSelection] A category purchase takes only op=buy, empireId and category=Luxury or Strategic.";
        if (!Single())return "ERROR [TradeSelection] Select a single resource, or explicitly select an entire category.";
        if (Only("resource","count") && PositiveCount() ||
            Only("resource","buyAllAffordable") && Yes("buyAllAffordable"))return null;
        return "ERROR [InvalidTradeCount] To buy one resource, specify its new positive TOTAL count or buyAllAffordable=true. Supply exactly one.";
    }
}
