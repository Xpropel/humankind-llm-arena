using System.Diagnostics;
using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static (string? Error, GameActionCommandDto? Cmd)? TryTranslateMilitaryCommand(
        string callId,
        string lowerTool,
        Dictionary<string, string> args,
        EmpireCompleteHumanView view,
        Dictionary<string, string> p,
        int worldW)
    {
        bool TryResolveCoordTile(out int tileIndex, out string? coordErr) =>
            TryResolveCoordTileStatic(args, view, worldW, out tileIndex, out coordErr);

        bool live=PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion);
        if (live && MilitaryOrderArguments.Check(lowerTool,args) is string shapeError)
            return (shapeError,null);

        string bridgeAction;
        switch (lowerTool)
        {
            case "army_cursor_order":
                return ArmyCursorCommands.Order(callId,args,view);
            case "move_army":
            {
                bridgeAction="move_army";
                p["armyGuid"]=args.GetValueOrDefault("armyId")?.Trim()??"";
                if (!TryResolveCoordTile(out int tile,out var error))return (error??"ERROR [MissingCoordinates] Supply x and y.",null);
                p["tileIndex"]=tile.ToString(CultureInfo.InvariantCulture);
                if (PlayerRouteInput.Copy(args,p) is {} message)return (message,null);
                break;
            }
            case "auto_explore":
                bridgeAction="toggle_auto_explore";
                p["armyGuid"]=args.GetValueOrDefault("armyId")?.Trim()??"";
                if (!bool.TryParse(args.GetValueOrDefault("enabled"),out var enabled))
                    return ("ERROR [MissingState] Supply enabled=true or false.",null);
                p["enabled"]=enabled?"true":"false";
                break;
            case "attack":
            {
                string mode=args.GetValueOrDefault("mode")?.Trim().ToLowerInvariant()??"";
                if (mode is not ("direct" or "move"))return ("ERROR [MissingAttackMode] Choose direct or move.",null);
                if (!ulong.TryParse(args.GetValueOrDefault("targetId"),NumberStyles.None,CultureInfo.InvariantCulture,out var target) ||
                    target==0 || view.Military.OwnArmies.Any(a=>a.ArmyGuid==target) ||
                    view.Settlements.Any(s=>s.SettlementGuid==target))
                    return ("ERROR [SelectVisibleTarget] Pass an exact visible foreign army or district targetId from battle_preview.",null);
                p["attackerArmyGuid"]=args.GetValueOrDefault("armyId")?.Trim()??"";
                p["targetGuid"]=target.ToString(CultureInfo.InvariantCulture);
                var hasPosition=TryResolveCoordTile(out int at,out var issue);
                if (hasPosition || issue!=null)
                {
                    if (!hasPosition)return (issue??"ERROR [MissingCoordinates] Supply both x and y.",null);
                    if (FieldOperationRules.Visible(view,at)==null)return ("ERROR [TargetNotVisible] Refresh your own map.",null);
                    p["tileIndex"]=at.ToString(CultureInfo.InvariantCulture);
                }
                if (mode=="direct")
                {
                    if (PlayerRouteInput.Keys.Any(args.ContainsKey) ||
                        !bool.TryParse(args.GetValueOrDefault("useInstantResolve"),out var instant))
                        return ("ERROR [DirectBattle] Supply useInstantResolve=true or false and omit path parameters.",null);
                    bridgeAction="create_battle";
                    p["useInstantResolve"]=instant?"true":"false";
                }
                else
                {
                    if (args.ContainsKey("useInstantResolve"))return ("ERROR [MoveAndEngage] This native order has no instant option.",null);
                    if (PlayerRouteInput.Copy(args,p) is {} message)return (message,null);
                    bridgeAction="goto_and_create_battle";
                }
                break;
            }

            case "army_transfer":
            case "army_upkeep":
            case "army_action":
            {
                string aOp = (args.GetValueOrDefault("op") ?? string.Empty).Trim().ToLowerInvariant();
                string srcArmy = (args.GetValueOrDefault("armyId") ?? string.Empty).Trim();
                if (aOp!="upgrade" && args.ContainsKey("upgradeNames"))
                    return ("ERROR [UpgradeSelection] Only an upgrade takes target names.",null);
                switch (aOp)
                {
                    case "split":
                        bridgeAction = "split_army";
                        p["armyGuid"] = srcArmy;
                        p["unitGuids"] = (args.GetValueOrDefault("units") ?? string.Empty).Trim();
                        if (!TryResolveCoordTile(out int spTile, out string? spErr))
                            return (spErr ?? "ERROR [MissingCoordinates]: `split` requires destination `x` and `y`.", null);
                        p["tileIndex"] = spTile.ToString(CultureInfo.InvariantCulture);
                        break;
                    case "merge":
                        bridgeAction = "transfer_units";
                        p["sourceArmyGuid"] = srcArmy;
                        {
                            string? targetAliasErr = TryResolveTargetEntityAlias(args, "targetArmyId", "targetId", out string mergeTargetArmyId);
                            if (targetAliasErr != null) return (targetAliasErr, null);
                            if (string.IsNullOrEmpty(mergeTargetArmyId))
                                return ("ERROR [MissingTargetArmyId]: `army_transfer(op=\"merge\")` requires `targetArmyId` (the adjacent receiving army).", null);
                            p["targetArmyGuid"] = mergeTargetArmyId;
                        }
                        p["unitGuids"] = (args.GetValueOrDefault("units") ?? string.Empty).Trim();
                        if (string.IsNullOrWhiteSpace(p["unitGuids"]))
                            return ("ERROR [MissingUnits]: `army_transfer(op=\"merge\")` requires comma-separated `units` (unitGuids from the source army).", null);
                        break;
                    case "heal":
                    case "upgrade":
                    case "disband":
                    {
                        string srcEntity = !string.IsNullOrEmpty(srcArmy) ? srcArmy
                            : (aOp is "heal" or "upgrade" ? (args.GetValueOrDefault("squadronId") ?? string.Empty).Trim() : string.Empty);
                        if (!FieldOperationRules.TryUnits(args.GetValueOrDefault("units"),out var selection) ||
                            !ulong.TryParse(srcEntity,NumberStyles.None,CultureInfo.InvariantCulture,out var selectedEntity))
                            return ("ERROR [InvalidUnitIds] Supply distinct unit IDs from the selected own army.",null);
                        var roster=FieldOperationRules.Army(view,selectedEntity);
                        var sqRoster=roster==null && aOp is "heal" or "upgrade"
                            ? FieldOperationRules.Squadron(view,selectedEntity)
                            : null;
                        if (roster==null && sqRoster==null)
                            return ("ERROR [InvalidUnitIds] Supply distinct unit IDs from the selected own army.",null);
                        var unitList=roster!=null ? roster.Units : sqRoster!.Units;
                        var exact=new List<UnitCompleteState>();
                        foreach (ulong uid in selection)
                        {
                            var rows=unitList.Where(u=>u.UnitGuid==uid).Take(2).ToList();
                            if (rows.Count!=1)return (roster!=null ? "ERROR [ArmyRosterChanged] Choose exact members of this army." : "ERROR [SquadronRosterChanged] Choose exact members of this squadron.",null);
                            exact.Add(rows[0]);
                        }
                        bridgeAction=aOp+"_units";
                        p["entityGuid"]=srcEntity;
                        p["unitGuids"]=string.Join(",",selection);
                        if (aOp=="upgrade")
                        {
                            if (exact.Any(u => !u.HasUpgrade.HasValue))
                                return ("ERROR [UpgradeLegalityUnavailable] Engine upgrade availability (HasUpgrade) is unavailable for one or more selected units. Refresh the unit roster before retrying.", null);
                            if (exact.Any(u => u.HasUpgrade != true || string.IsNullOrWhiteSpace(u.UpgradeDefinitionName) ||
                                u.UpgradeDefinitionName.Contains(',')))
                                return ("ERROR [UpgradeTargetUnavailable] Refresh the selected unit definitions.", null);
                            var names=exact.Select(u=>u.UpgradeDefinitionName).ToArray();
                            if (args.TryGetValue("upgradeNames",out var wanted) &&
                                (wanted==null || !wanted.Split(',',StringSplitOptions.TrimEntries).SequenceEqual(names,StringComparer.Ordinal)))
                                return ("ERROR [UpgradeTargetChanged] Match each selected unit to its displayed UpgradeTarget, in order.",null);
                            p["upgradeNames"]=string.Join(",",names);
                        }
                        if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
                        {
                            string? denied=roster!=null
                                ? CheckUnitSelection(view,roster,p,bridgeAction)
                                : CheckSquadronUnitSelection(view,sqRoster!,p,bridgeAction);
                            if (denied!=null)return (denied,null);
                        }
                        break;
                    }
                    case "ransack":
                        bridgeAction="ransack_tile";
                        p["armyGuid"]=srcArmy;
                        if (!TryResolveCoordTile(out var rk,out var re))return (re??"ERROR [MissingCoordinates] Select x and y.",null);
                        if (!bool.TryParse(args.GetValueOrDefault("stop"),out var stopRansack))
                            return ("ERROR [MissingState] Supply stop=true or false.",null);
                        p["tileIndex"]=rk.ToString(CultureInfo.InvariantCulture);
                        p["stop"]=stopRansack?"true":"false";
                        break;
                    case "awake_state":
                    {
                        string? next=args.GetValueOrDefault("awakeState");
                        var targetArmy = ulong.TryParse(srcArmy,NumberStyles.None,CultureInfo.InvariantCulture,out var armyId)
                            ? FieldIdentity.Army(view,armyId) : null;
                        if(!ArmyReadinessOptions.Known(next) ||
                            targetArmy==null || targetArmy.IsLocked!=false || targetArmy.OwnCondition?.IsLockedByBattle==true ||
                            FormationRoster.Select(view,false,armyId) is not {} formation ||
                            targetArmy.OwnCondition?.AwakeState is not {} current ||
                            !ArmyReadinessOptions.Known(current) || current==next)
                            return ("ERROR [ArmyAwake] Select a different named awakeState for an unlocked observed own army.",null);
                        bridgeAction="change_army_awake_state";
                        p["armyGuid"]=srcArmy;
                        p["expectedOrigin"]=formation.Tile.ToString(CultureInfo.InvariantCulture);
                        p["expectedState"]=current;
                        p["observedRoster"]=string.Join(",",formation.Units);
                        p["awakeState"]=next!;
                        break;
                    }
                    case "continue_routes":
                    {
                        var resumable=ArmyReadinessOptions.Continuing(view);
                        if(resumable is not {Length:>0} group ||
                            !FieldOperationRules.TryUnits(args.GetValueOrDefault("armyIds"),out var all) ||
                            !group.Select(a=>a.ArmyGuid).SequenceEqual(all.Order()))
                        {
                            if(live && lowerTool=="army_upkeep" && resumable is {Length:0} &&
                                EmptyRouteRefusal(view,args) is string explanation)
                                return (explanation,null);
                            if(live && lowerTool=="army_upkeep" && resumable is {Length:>0} observedGroup &&
                                ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))
                                return (DifferentRouteGroup(view,args,observedGroup),null);
                            var option=ArmyReadinessOptions.FurtherControl(view);
                            string hint=option==null || view.Meta.SandboxFrame<0
                                ? "Refresh the military panel to recheck your routes."
                                : $"Your options at T{view.Meta.Turn} F{view.Meta.SandboxFrame}: {option}";
                            return ("ERROR [RouteSelection] Use the complete current list of armies marked for resuming routes. "+hint,null);
                        }
                        bridgeAction="further_actions";
                        p["armyIds"]=string.Join(",",group.Select(a=>a.ArmyGuid));
                        p["origins"]=string.Join(",",group.Select(a=>a.TileIndex));
                        break;
                    }
                    case "cancel_move":
                        bridgeAction = "cancel_army_movement";
                        p["armyGuid"] = srcArmy;
                        break;
                    case "cancel_annexation":
                    {
                        if (!ulong.TryParse(srcArmy,out var chosen) || FieldOperationRules.Army(view,chosen) is not {} actor ||
                            actor.State!="StealingTerritory" || actor.TileIndex<0)
                            return ("ERROR [NoActiveAnnexation] Select your own army currently annexing territory.",null);
                        bridgeAction="cancel_army_action";
                        p["armyGuid"]=srcArmy;
                        p["expectedOrigin"]=actor.TileIndex.ToString(CultureInfo.InvariantCulture);
                        p["expectedState"]=actor.State;
                        break;
                    }
                    case "cut_forest":
                    case "move_cut_forest":
                    case "settler_found":
                    case "move_settler_found":
                    {
                        bool move=aOp.StartsWith("move_",StringComparison.Ordinal);
                        bool found=aOp.EndsWith("settler_found",StringComparison.Ordinal);
                        bridgeAction=(move?"goto_and_":"")+(found?"use_settler_ability":"cut_forest");
                        p["armyGuid"]=srcArmy;
                        if (!TryResolveCoordTile(out int cell,out var why))return (why??"ERROR [MissingCoordinates] Specify x and y.",null);
                        p["tileIndex"]=cell.ToString(CultureInfo.InvariantCulture);
                        if (found)
                        {
                            if (!FieldOperationRules.TryUnits(args.GetValueOrDefault("units"),out var builders) || builders.Length!=1)
                                return ("ERROR [SelectSettler] Choose one own settler unit ID.",null);
                            p["unitGuid"]=builders[0].ToString(CultureInfo.InvariantCulture);
                        }
                        if (!move && !found)
                        {
                            if (!bool.TryParse(args.GetValueOrDefault("stop"),out var stop))
                                return ("ERROR [MissingState] Supply stop=true or false.",null);
                            p["stop"]=stop?"true":"false";
                        }
                        else if (args.ContainsKey("stop"))return ("ERROR [UnexpectedStop] This order takes no stop option.",null);
                        if (move && PlayerRouteInput.Copy(args,p) is {} pathError)return (pathError,null);
                        break;
                    }
                    case "airlift":
                        bridgeAction = "use_airport";
                        p["armyGuid"] = srcArmy;
                        if (!TryResolveCoordTile(out int alTile, out string? alErr))
                            return (alErr ?? "ERROR [MissingCoordinates]: `airlift` requires destination Airport `x` and `y`.", null);
                        p["tileIndex"] = alTile.ToString(CultureInfo.InvariantCulture);
                        break;
                    case "artillery_strike":
                        bridgeAction = "artillery_strike";
                        p["armyGuid"] = srcArmy;
                        if (!FieldOperationRules.TryUnits(args.GetValueOrDefault("units"), out var firing) || firing.Length != 1)
                            return ("ERROR [SelectUnit]: Select exactly one own artillery unit from this army.", null);
                        p["unitGuid"] = firing[0].ToString(CultureInfo.InvariantCulture);
                        if (!TryResolveCoordTile(out int artTile, out string? artErr))
                            return (artErr ?? "ERROR [MissingCoordinates]: `artillery_strike` requires target `x` and `y`.", null);
                        p["tileIndex"] = artTile.ToString(CultureInfo.InvariantCulture);
                        break;
                    case "reinforce":
                    case "move_reinforce":
                        bridgeAction=aOp=="reinforce"?"join_battle":"goto_and_join_battle";
                        p["armyGuid"]=srcArmy;
                        p["battleGuid"]=args.GetValueOrDefault("battleId")?.Trim()??"";
                        if (aOp=="move_reinforce")
                        {
                            if (!TryResolveCoordTile(out int tile,out var err))return (err??"ERROR [MissingCoordinates] Specify x and y.",null);
                            p["tileIndex"]=tile.ToString(CultureInfo.InvariantCulture);
                            if (PlayerRouteInput.Copy(args,p) is {} routeError)return (routeError,null);
                        }
                        else if (args.ContainsKey("x") || args.ContainsKey("y") || PlayerRouteInput.Keys.Any(args.ContainsKey))
                            return ("ERROR [JoinBattle] Direct join takes no movement parameters.",null);
                        break;
                    default:
                        return ($"ERROR [InvalidArmyOp]: Unsupported op `{aOp}`. Use `army_transfer` (`split|merge`) or `army_upkeep` (`heal|upgrade|ransack|disband|cancel_move|cut_forest|settler_found|airlift|artillery_strike|reinforce`).", null);
                }
                break;
            }

            case "battle_command":
            {
                p["battleGuid"] = (args.GetValueOrDefault("battleId") ?? string.Empty).Trim();
                string bAct = (args.GetValueOrDefault("action") ?? "").Trim().ToLowerInvariant();
                int position=0;
                if (bAct==TacticalRules.Reorder)
                {
                    if(!int.TryParse(args.GetValueOrDefault("position"),NumberStyles.None,CultureInfo.InvariantCulture,out position) || position<=0)
                        return ("ERROR [ReservePosition]: Select a 1-based position in this unit's own reserve queue.",null);
                }
                else if (args.ContainsKey("position"))return ("ERROR [UnexpectedPosition]: Only reorder_reserve takes position.",null);
                if (bAct is not ("ai" or "auto_deploy") && args.ContainsKey("enabled"))
                    return ("ERROR [UnexpectedState] Only ai and auto_deploy take enabled.",null);
                if (TacticalRules.IsTactical(bAct))
                {
                    if (!ulong.TryParse(p["battleGuid"], out ulong guid) || guid == 0)
                        return ("ERROR [MissingBattleId]: Copy the battleId from your military panel.", null);
                    ulong unit = 0;
                    if (TacticalRules.IsUnitAction(bAct))
                    {
                        if (!ulong.TryParse(args.GetValueOrDefault("battleUnitId"), NumberStyles.None,
                            CultureInfo.InvariantCulture, out unit) || unit == 0)
                            return (bAct == TacticalRules.Deploy
                                ? "ERROR [MissingBattleUnitId]: For deploy_reserve, copy your reserve battleUnitId from this battle's roster. Omit x/y."
                                : "ERROR [MissingBattleUnitId]: Copy a battleUnitId from this battle panel.", null);
                    }
                    else if (args.ContainsKey("battleUnitId"))
                        return ("ERROR [UnexpectedBattleUnit]: Ending a phase takes no unit.", null);
                    int target = -1;
                    if (TacticalRules.IsCellAction(bAct))
                    {
                        if (!int.TryParse(args.GetValueOrDefault("x"), NumberStyles.None, CultureInfo.InvariantCulture, out int x) ||
                            !int.TryParse(args.GetValueOrDefault("y"), NumberStyles.None, CultureInfo.InvariantCulture, out int y) ||
                            x >= view.Meta.WorldWidth || y >= view.Meta.WorldHeight ||
                            (long)y * view.Meta.WorldWidth + x > int.MaxValue)
                            return ("ERROR [BattleCoordinates]: Copy a visible cell from this battle.", null);
                        target = y * view.Meta.WorldWidth + x;
                    }
                    else if (args.ContainsKey("x") || args.ContainsKey("y"))
                        return ("ERROR [UnexpectedBattleCell]: This action takes no coordinates.", null);
                    int? via = null;
                    if (args.TryGetValue("penultimateTileIndex", out var pathInput))
                    {
                        if (!TacticalRules.MovingAttack(bAct) ||
                            !int.TryParse(pathInput, NumberStyles.None, CultureInfo.InvariantCulture, out int tile))
                            return ("ERROR [BattleApproach]: Choose a visible approach tile for a move-and-attack.", null);
                        via = tile;
                    }
                    var q = TacticalRules.Select(view, guid, unit, target, bAct, position, via);
                    if (q == null) return ("ERROR [BattleSelectionUnavailable]: "+DeploymentMenu.SelectionProblem(view,guid,unit,target,bAct), null);
                    return (null, new GameActionCommandDto { ActionId = callId, ActionType = "battle_tactical",
                        Parameters = TacticalRules.Bind(q, bAct) });
                }
                if (args.ContainsKey("battleUnitId") || args.ContainsKey("x") || args.ContainsKey("y") || args.ContainsKey("penultimateTileIndex"))
                    return ("ERROR [UnexpectedBattleSelection]: Battle-wide orders take no unit or cell.", null);
                bridgeAction = bAct switch
                {
                    "instant" => "instant_resolve_battle",
                    "confirm" => "confirm_battle",
                    "retreat" => "retreat_battle",
                    "ack" => "acknowledge_battle_result",
                    "ai" => "set_battle_ai_control",
                    "auto_deploy" => "set_battle_auto_deploy",
                    "surrender" => "battle_surrender",
                    _ => ""
                };
                if (bridgeAction.Length==0)return ("ERROR [InvalidBattleAction] Choose one listed action.",null);
                if (bAct is "ai" or "auto_deploy")
                {
                    if (!bool.TryParse(args.GetValueOrDefault("enabled"),out var active))
                        return ("ERROR [MissingState] Choose enabled=true or false.",null);
                    p["enabled"]=active?"true":"false";
                }
                break;
            }

            case "siege_command":
                bridgeAction = "manage_siege";
                p["battleGuid"] = (args.GetValueOrDefault("battleId") ?? string.Empty).Trim();
                p["decision"] = (args.GetValueOrDefault("action") ?? "").Trim().ToLowerInvariant();
                if (p["decision"] is not ("continue" or "assault" or "abandon" or "sortie" or "surrender"))
                    return ("ERROR [InvalidSiegeAction]: Choose a listed siege action.", null);
                break;

            case "acknowledge_report":
            {
                var reportId=args.GetValueOrDefault("reportId");
                var matches=PlayerMissionReports.Pending(view).Where(row=>row.ReportId==reportId).Take(2).ToList();
                if (matches.Count!=1)return ("ERROR [StaleReport] No order sent. Use one exact current reportId from " +
                    "the tool choices or view_panel(tab=\"military\",targetId=\"reports\"). A location or heading is not a reportId.",null);
                bridgeAction=matches[0].Action;
                p["reportId"]=matches[0].ReportId;
                break;
            }
            case "air_command":
            {
                string airOp = (args.GetValueOrDefault("op") ?? string.Empty).Trim().ToLowerInvariant();
                string sqId = (args.GetValueOrDefault("squadronId") ?? string.Empty).Trim();
                p["squadronGuid"] = sqId;
                if (args.TryGetValue("units", out string? uCsv) && !string.IsNullOrWhiteSpace(uCsv))
                {
                    if (!FieldOperationRules.TryUnits(uCsv, out var ids))
                        return ("ERROR [SelectUnits]: Use a unique, comma-separated list of own squadron unit IDs.", null);
                    if (airOp is "missile_strike" or "nuclear_strike")
                    {
                        if (ids.Length != 1) return ("ERROR [SelectUnit]: This order accepts exactly one unit.", null);
                        p["unitGuid"] = ids[0].ToString(CultureInfo.InvariantCulture);
                    }
                    else p["unitGuids"] = string.Join(",", ids);
                }
                if (args.ContainsKey("x") != args.ContainsKey("y"))
                    return ("ERROR [MissingCoordinates]: Supply both x and y.", null);
                if (TryResolveCoordTile(out int airTile, out string? airErr)) p["tileIndex"] = airTile.ToString(CultureInfo.InvariantCulture);
                else if (airErr != null) return (airErr, null);

                switch (airOp)
                {
                    case "fly_to": bridgeAction = "fly_squadron"; break;
                    case "air_strike": bridgeAction = "air_strike"; break;
                    case "patrol":
                        bridgeAction = "toggle_squadron_patrol";
                        if (!bool.TryParse(args.GetValueOrDefault("enabled"), out bool setPatrol))
                            return ("ERROR [PatrolState]: Specify enabled=true or false.", null);
                        p["enabled"]=setPatrol?"true":"false";
                        break;
                    case "merge":
                        bridgeAction = "merge_squadron";
                        {
                            string? sqAliasErr = TryResolveTargetEntityAlias(args, "targetSquadronId", "targetId", out string mergeTargetSquadronId);
                            if (sqAliasErr != null) return (sqAliasErr, null);
                            p["targetSquadronGuid"] = mergeTargetSquadronId;
                            if (!p.TryGetValue("tileIndex",out var supplied) ||
                                !ulong.TryParse(mergeTargetSquadronId,NumberStyles.None,CultureInfo.InvariantCulture,out ulong mergeId) ||
                                mergeId==0 || live && (FieldOperationRules.Squadron(view,mergeId) is not { } to ||
                                    to.TileIndex.ToString(CultureInfo.InvariantCulture)!=supplied))
                                return ("ERROR [MergeTarget] Supply the selected receiving squadron and its current x and y.",null);
                        }
                        break;
                    case "split": bridgeAction = "split_squadron"; break;
                    case "disband":
                        bridgeAction="disband_air_units";
                        if (!live || FieldOperationRules.Check(view,bridgeAction,p)!=null)
                            return ("ERROR [SelectUnits] Choose explicit unit IDs from one current own squadron.",null);
                        break;
                    case "missile_strike": bridgeAction = "missile_strike"; break;
                    case "nuclear_strike": bridgeAction = "nuclear_strike"; break;
                    default:
                        return ($"ERROR [InvalidAirOp]: Unsupported `air_command` op `{airOp}`.", null);
                }
                break;
            }

            case "agent_action":
            {
                string agOp = (args.GetValueOrDefault("op") ?? string.Empty).Trim().ToLowerInvariant();
                p["armyGuid"] = (args.GetValueOrDefault("armyId") ?? string.Empty).Trim();
                if (args.TryGetValue("unitId", out string? uid) && !string.IsNullOrWhiteSpace(uid)) p["unitGuid"] = uid.Trim();
                if (!TryResolveCoordTile(out int agTile, out string? agErr))
                    return (agErr ?? "ERROR [MissingCoordinates]: `agent_action` requires target `x` and `y`.", null);
                p["tileIndex"] = agTile.ToString(CultureInfo.InvariantCulture);
                if (args.TryGetValue("stop", out string? stp) && !string.IsNullOrWhiteSpace(stp)) p["stop"] = stp.Trim();
                bridgeAction = agOp switch
                {
                    "watch_city" => "watch_city",
                    "manipulate_city" => "manipulate_city",
                    "disrupt_district" => "disrupt_district",
                    "exploit_district" => "exploit_district",
                    "steal_trade" => "steal_trade",
                    "track_army" => "track_army",
                    "disorganize_army" => "disorganize_army",
                    "decoy" => "create_army_decoy",
                    _ => string.Empty
                };
                if (string.IsNullOrEmpty(bridgeAction))
                    return ($"ERROR [InvalidAgentOp]: Unsupported `agent_action` op `{agOp}`.", null);
                if (FieldOperationRules.RequiresArmyContact(bridgeAction))
                {
                    var contact=FieldOperationRules.VisibleForeignArmy(view,agTile);
                    if (contact==null || !ulong.TryParse(args.GetValueOrDefault("targetArmyId"),NumberStyles.None,
                            CultureInfo.InvariantCulture,out var expected) || expected!=contact.ArmyGuid)
                        return ("ERROR [VisibleArmyRequired] Choose a current foreign army on the selected tile.",null);
                    p["targetGuid"]=expected.ToString(CultureInfo.InvariantCulture);
                    p["observedOwner"]=contact.OwnerEmpireIndex.ToString(CultureInfo.InvariantCulture);
                }
                else if (args.ContainsKey("targetArmyId"))
                    return ("ERROR [ArmyTarget] Only track_army and disorganize_army take targetArmyId.",null);
                if (bridgeAction is "track_army" or "disorganize_army" or "create_army_decoy")
                {
                    if (!p.ContainsKey("unitGuid") || p.ContainsKey("stop"))
                        return ("ERROR [SelectAgent] Choose one own unitId and omit stop.",null);
                }
                else if (!bool.TryParse(p.GetValueOrDefault("stop"),out _))
                    return ("ERROR [MissingState] Choose stop=true or false.",null);
                break;
            }
            default:
                return null;
        }

        return (null, new GameActionCommandDto
        {
            ActionId = callId,
            ActionType = bridgeAction,
            Parameters = p
        });
    }

    // A new command using the current group may select entirely different armies.
    // Read the same own group as the translator. Never turn a rejection into a replacement command.
    private static string DifferentRouteGroup(EmpireCompleteHumanView view,Dictionary<string,string> args,
        ArmyCompleteState[] current)
    {
        const string start="ERROR [RouteSelection] No order sent. ";
        const string check=" Check view_panel(tab=\"military\").";
        const string unknown=start+"Do not substitute another group."+check;
        static string Csv(IEnumerable<ulong> ids)=>string.Join(",",ids.Select(id=>id.ToString(CultureInfo.InvariantCulture)));
        var m=view.Meta;
        var own=view.Military.OwnArmies;
        string? raw=args.GetValueOrDefault("armyIds");
        if(!m.IsAlive || m.WorldSeed.HasValue || m.Turn<1 || m.EmpireIndex<0 || m.EmpireIndex>=m.NumberOfMajorEmpires ||
            m.SandboxFrame<0 || m.SeatObservationSequence is not >0 || m.CapturedAtUtc==default ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) || view.UnavailableSections?.Count!=0 ||
            own.Count!=view.Military.OwnArmyCount || own.Count!=view.Military.OwnArmiesTotalCount ||
            own.Any(a=>a.OwnCondition is not {OwnRosterVerified:true,HasGoToAction:bool,CanFurtherGoToAction:bool} ||
                a.OwnCondition.HasGoToAction==false && a.OwnCondition.CanFurtherGoToAction==true) ||
            current.Any(a=>a.IsLocked!=false || a.OwnCondition?.IsLockedByBattle!=false) ||
            args.Count!=2 || !FieldOperationRules.TryUnits(raw,out var requested) || Csv(requested)!=raw ||
            requested.Any(id=>FieldIdentity.Army(view,id)==null))return unknown;

        var ids=current.Select(a=>a.ArmyGuid).ToArray();
        int common=requested.Intersect(ids).Count();
        string reason=common==0
            ? requested.Length==1 && FieldIdentity.Army(view,requested[0])?.OwnCondition is {HasGoToAction:true,CanFurtherGoToAction:false}
                ? "GoTo active. This army cannot use continue_routes now. Only other armies are in the group."
                : "The group contains none of the requested armies."
            : common==requested.Length ? "The full group includes additional armies."
            : common==ids.Length ? "The group excludes some requested armies."
            : "The group excludes some requested armies and includes others.";
        return start+reason+check+FormattableString.Invariant($" Group readback T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame} O{m.SeatObservationSequence} armyIds=\"{Csv(ids)}\".");
    }
}
