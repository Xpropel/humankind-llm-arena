using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// Validate the caller's selection without changing a target, operation, order or value.
// If an item fails, reject the whole proposal before dispatching any part of it.
public static class CommandPreFlightSanitizer
{
    public static (List<GameActionCommandDto> SanitizedCommands,List<string> FeedbackNotes) SanitizeBatch(
        EmpireCompleteHumanView view,List<GameActionCommandDto> rawCommands)
    {
        var valid=new List<GameActionCommandDto>();
        try
        {
            if (!PendingChoiceBatch.Distinct(rawCommands))
                throw new PlayerInputError("Submit one explicit choice per event.");
            foreach (var cmd in rawCommands)
            {
                if (cmd==null || string.IsNullOrWhiteSpace(cmd.ActionType))
                    throw new PlayerInputError("Select one explicit action.");
                string action=cmd.ActionType.Trim().ToLowerInvariant();
                var p=StrictInput.Parameters(cmd.Parameters);
                ulong Id(string key)=>StrictInput.Guid(StrictInput.Text(p,key),key);
                if (p.ContainsKey("settlementGuid"))
                {
                    ulong settlement=Id("settlementGuid");
                    if (view.Settlements.Count(s=>s.SettlementGuid==settlement)!=1)
                        throw new PlayerInputError("Choose a current own settlement by ID.");
                }
                if (p.ContainsKey("unitGuids"))StrictInput.Identifiers(p["unitGuids"],"unitGuids");
                switch (action)
                {
                    case "choose_narrative_event":
                        ulong id=Id("eventGuid");
                        int choice=StrictInput.NonNegative(p,"choiceIndex");
                        if (!NarrativeScope.Scoped(view) || (NarrativeScope.Current(view.Meta) &&
                            !HumankindArena.CliHost.PlayerEventReadings.CanNarrative(view,id,choice)) ||
                            view.EventsAndNotifications.PendingNarrativeEvents.Count(e=>
                            e.EventGuid==id && e.Choices.Count(c=>c.ChoiceIndex==choice && c.IsAvailable)==1)!=1)
                            throw new PlayerInputError("Choose one listed option on the selected pending event.");
                        break;
                    case "found_outpost": case "goto_and_settle": case "move_army":
                        int tile=StrictInput.NonNegative(p,"tileIndex");
                        var own=FieldOperationRules.Army(view,Id("armyGuid"));
                        if (own==null)throw new PlayerInputError("Choose the current own army by ID.");
                        if (tile>=(long)view.Meta.WorldWidth*view.Meta.WorldHeight)
                            throw new PlayerInputError("Tile outside this map.");
                        if (action=="found_outpost" && tile!=own.TileIndex)
                            throw new PlayerInputError("Choose the current tile or an explicit move and settle order.");
                        if (action!="found_outpost")StrictInput.Positive(p,"maxTurns");
                        if (action!="move_army")StrictInput.Flag(p,"convertIntoCity");
                        break;
                    case "enqueue_construction": case "leave_shared_project": case "participate_shared_project": case "start_empire_wide_construction":
                        Id("settlementGuid");
                        StrictInput.Text(p,"constructibleName");
                        if (action=="enqueue_construction")StrictInput.Flag(p,"atTop");
                        if (action=="start_empire_wide_construction")StrictInput.NonNegative(p,"tileIndex");
                        break;
                    case "buyout_construction": case "buyout_available_construction":
                        Id("settlementGuid");
                        StrictInput.Text(p,"currency");
                        if (action=="buyout_construction")StrictInput.NonNegative(p,"constructionIndex");
                        else
                        {
                            StrictInput.Text(p,"constructibleName");
                            if (p.ContainsKey("review"))StrictInput.Text(p,"review");
                            if (p.ContainsKey("tileIndex") || p.ContainsKey("review"))StrictInput.NonNegative(p,"tileIndex");
                        }
                        break;
                    case "heal_units": case "upgrade_units": case "disband_units":
                        ulong entityId=Id("entityGuid");
                        var units=action=="disband_units"
                            ? FieldOperationRules.Army(view,entityId)?.Units
                            : FieldOperationRules.Army(view,entityId)?.Units ?? FieldOperationRules.Squadron(view,entityId)?.Units;
                        if (units==null || StrictInput.Identifiers(StrictInput.Text(p,"unitGuids"),"unitGuids")
                            .Any(u=>units.Count(row=>row!=null && row.UnitGuid==u)!=1))
                            throw new PlayerInputError("Select current members of your own formation.");
                        break;
                    case "attack_target": case "create_battle": case "goto_and_create_battle":
                        Id("attackerArmyGuid");
                        Id("targetGuid");
                        if (action=="goto_and_create_battle") StrictInput.Positive(p,"maxTurns");
                        else StrictInput.Flag(p,"useInstantResolve");
                        break;
                    case "confirm_battle": case "instant_resolve_battle": case "set_battle_ai_control":
                    case "set_battle_auto_deploy": case "retreat_battle": case "battle_surrender":
                    case "acknowledge_battle_result": case "manage_siege": case "join_battle":
                    case "reinforce_battle": case "goto_and_join_battle":
                        Id("battleGuid");
                        break;
                }
                valid.Add(new GameActionCommandDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Parameters=p});
            }
            return (valid,new());
        }
        catch (PlayerInputError e) { return (new(),new(){e.Message}); }
    }
}
