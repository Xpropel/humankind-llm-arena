using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// A tool can span several atomic orders. This journal describes the observations
// entering and leaving the tool. It never certifies an order or performs a read.
public sealed record PlayerOrderObservation(int EmpireIndex,int Turn,string GameId,string LoadId,
    int InputFrame,int? ReturnedFrame,string[] ActionIds,JsonElement Input,JsonElement? Returned)
{
    internal static PlayerOrderObservation? Capture(int seat,int turn,EmpireCompleteHumanView? input,
        ToolProcessOutcome outcome)
    {
        if(input?.Meta is not {} m || m.EmpireIndex!=seat || seat<0 || m.Turn!=turn ||
            m.WorldSeed.HasValue || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            m.SandboxFrame<0 || outcome.AuditedActions.Count==0)return null;
        var orders=outcome.AuditedActions;
        if(orders.Any(pair=>pair.Cmd==null || pair.Res==null || string.IsNullOrWhiteSpace(pair.Cmd.ActionId) ||
            pair.Cmd.ActionId!=pair.Res.ActionId || pair.Cmd.ActionType!=pair.Res.ActionType))return null;
        string[] ids=orders.Select(pair=>pair.Cmd.ActionId).ToArray();
        if(ids.Distinct(StringComparer.Ordinal).Count()!=ids.Length)return null;
        var output=outcome.UpdatedView;
        bool distinct=output?.Meta!=null && !ReferenceEquals(input,output);
        if(distinct && (!PlayerViewBoundary.SameFrameScope(input,output) ||
            output!.Meta.WorldSeed.HasValue || output.Meta.SandboxFrame<m.SandboxFrame))return null;

        var commands=orders.Select(r=>r.Cmd).ToArray();
        // No input parameters, prose, private identity bindings or full snapshots
        // enter this excerpt. Missing or out-of-scope sections stay unobserved.
        object? Battle(EmpireCompleteHumanView v,GameActionCommandDto cmd)
        {
            if(commands.Length!=1)return null;
            if(cmd.ActionType=="retreat_battle" && !ReferenceEquals(input,v) &&
                ActionAvailabilityEvaluator.SupportsBridgeVersion(input,0,6,19) &&
                ulong.TryParse(cmd.Parameters?.GetValueOrDefault("battleGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) &&
                TacticalGuard.Find(input,id) is {} prior &&
                OwnRetreatReceipt.Closed(cmd,orders[0].Res,input,v,prior) is {} receipt)
                return new {OwnRetreatResult=receipt};
            if(cmd.ActionType=="retreat_battle" && ReferenceEquals(v,input) &&
               ObservedDefenderRetreat.Selection(input,cmd) is {} ownDefense)return ownDefense;
            return BattleOrderObservation.Select(v,cmd,input);
        }
        JsonElement Read(EmpireCompleteHumanView v)
        {
            bool complete=v.UnavailableSections is {Count:0};
            return JsonSerializer.SerializeToElement(new
            {
                v.UnavailableSections,
                Selections=complete?commands.Select(cmd=>BattleOrderObservation.Handles(cmd.ActionType)
                    ? Battle(v,cmd)
                    : ArmyTransferObservation.Handles(cmd.ActionType)
                    ? (commands.Length==1 && ArmyTransferObservation.Select(v,cmd,input) is {} own ? new { OwnTransfer=own } : null)
                    : Select(v,cmd,input)).ToArray():null
            });
        }
        return new(seat,turn,m.GameId,m.LoadId,m.SandboxFrame,distinct?output!.Meta.SandboxFrame:null,
            ids,Read(input),distinct?Read(output!):null);
    }

    private static object? Select(EmpireCompleteHumanView view,GameActionCommandDto cmd,EmpireCompleteHumanView input)
    {
        int me=view.Meta.EmpireIndex;
        var p=cmd.Parameters;
        if(p==null)return null;
        switch(cmd.ActionType)
        {
            case BattlePin.Action:
                if (p.Count!=1 || !p.TryGetValue("reportId",out var selectedReport) ||
                    PlayerMissionReports.Pending(input).Where(k=>k.ReportId==selectedReport &&
                    k.Action==BattlePin.Action).Take(2).ToArray() is not [{ResultBattleGuid:ulong battle}] ||
                    BattlePin.Find(input,battle) is not {} first || BattlePin.Find(view,battle) is not {} present ||
                    present.NotificationId!=first.NotificationId || present.ObservedAtTurn!=view.Meta.Turn ||
                    present.Status is not ("None" or "Read" or "Dismissed"))return null;
                return new{cmd.ActionId,Battle=battle,present.Status,present.ObservedAtTurn,
                    SameNotification=true,Pending=PlayerMissionReports.Pending(view).Any(x=>x.ResultBattleGuid==battle)};
            case "configure_surrender_terms":
            case "diplomatic_action":
            case "grievance_action_batch":
            case "grievance_action":
                if(!int.TryParse(p.GetValueOrDefault("otherEmpireIndex"),NumberStyles.None,
                    CultureInfo.InvariantCulture,out int other) || me==other ||
                    !DiplomaticViewerRules.KnowsMajor(view.Meta,other) || view.Diplomacy?.MajorRelations==null)
                    return null;
                var found=view.Diplomacy.MajorRelations.Where(r=>r?.OtherEmpireIndex==other).Take(2).ToArray();
                if(found.Length!=1)return null;
                var r=found[0];
                var c=r.Conflict;
                if(c!=null && (c.ViewerEmpireIndex!=me || c.PartnerEmpireIndex!=other))return null;
                bool Pair(int a,int b)=>(a==me && b==other)||(a==other && b==me);
                return new
                {
                    cmd.ActionId,r.OtherEmpireIndex,r.DiplomaticState,r.IsAtWar,
                    CrisisStatus=c?.CrisisStatus,LastRefuserEmpireIndex=c?.LastRefuserEmpireIndex,MustAnswerEnforcedDemand=c?.MustAnswerEnforcedDemand,
                    HasStalled=c?.HasStalled,DemandSourcesRead=c?.DemandSourcesRead,SurrenderSlotsRead=c?.SurrenderSlotsRead,
                    Treaty=c?.Treaty is {} t && Pair(t.InitiatorEmpireIndex,t.SignerEmpireIndex) ?
                        new {t.Category,t.Status,t.InitiatorEmpireIndex,t.SignerEmpireIndex,t.TurnProposed,t.TurnRefused}:null,
                    Demands=view.Diplomacy.Demands?.Where(x=>x!=null && Pair(x.InitiatorEmpireIndex,x.TargetEmpireIndex))
                        .Select(x=>new{x.Index,x.TurnCreated,x.InitiatorEmpireIndex,x.TargetEmpireIndex,x.Status}).ToArray(),
                    Terms=view.Diplomacy.SurrenderPropositions?.Where(x=>x!=null && Pair(x.WinnerEmpireIndex,x.LoserEmpireIndex) &&
                        DiplomaticViewerRules.CanReadSurrender(me,x.WinnerEmpireIndex,x.LoserEmpireIndex,x.EmpireToFill,x.Status))
                        .Select(x=>new{x.WinnerEmpireIndex,x.LoserEmpireIndex,x.EmpireToFill,x.EditorSlot,x.ReceivesEdits,
                            x.Status,IsForced=SurrenderBinding.IsDraft(x)?null:x.IsForced,
                            ProposedAtTurn=SurrenderBinding.IsDraft(x)?null:x.ProposedAtTurn,x.MustIncludeDemands,x.WinnerWarScoreExact,x.OverallDemandCostExact}).ToArray()
                };
            case "disband_air_units":
                if (!ulong.TryParse(p.GetValueOrDefault("squadronGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong squadron)
                    || squadron==0 || view.Military?.OwnSquadrons==null)return null;
                return new {cmd.ActionId,Squadrons=view.Military.OwnSquadrons.Where(s=>s?.OwnerEmpireIndex==me &&
                        s.SquadronGuid==squadron && s.OwnRosterVerified==true)
                    .Select(s=>new{s.SquadronGuid,s.TileIndex,s.SquadronState,s.IsLockedByBattle,
                        Members=s.Units?.Where(u=>u!=null).Select(u=>u.UnitGuid).ToArray()}).ToArray()};
            case "toggle_auto_explore":
                if (!ulong.TryParse(p.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong selected)
                    || FieldIdentity.Army(view,selected) is not {} army)return null;
                return new {cmd.ActionId,OwnExploration=new {army.ArmyGuid,army.IsAutoExplore,
                    AwakeState=ArmyReadinessOptions.Known(army.OwnCondition?.AwakeState) ? army.OwnCondition?.AwakeState : null}};
            case "cancel_army_movement":
                if(!ulong.TryParse(p.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong cancelGuid)
                    || cancelGuid==0 || view.Military?.OwnArmies==null)return null;
                return new {cmd.ActionId,Armies=view.Military.OwnArmies.Where(a=>a?.OwnerEmpireIndex==me && a.ArmyGuid==cancelGuid)
                    .Select(a=>new{a.ArmyGuid,a.TileIndex,a.State,a.IsLocked,HasGoToAction=a.OwnCondition?.HasGoToAction,
                        a.GoToDestinationTileIndex,a.GoToDestinationTurn}).ToArray()};
            case "move_army":
            case "disband_army":
            case "disband_units":
            case "create_battle":
            case "goto_and_create_battle":
                string key=cmd.ActionType is "move_army" or "disband_army"?"armyGuid":cmd.ActionType is "create_battle" or "goto_and_create_battle"?"attackerArmyGuid":"entityGuid";
                if(!ulong.TryParse(p.GetValueOrDefault(key),NumberStyles.None,CultureInfo.InvariantCulture,out ulong guid)
                    || guid==0 || view.Military?.OwnArmies==null)return null;
                return new {cmd.ActionId,Armies=view.Military.OwnArmies.Where(a=>a?.OwnerEmpireIndex==me && a.ArmyGuid==guid)
                    .Select(a=>new{a.ArmyGuid,a.TileIndex,a.State,a.IsLocked,a.GoToDestinationTileIndex,a.GoToDestinationTurn,
                        Members=a.Units?.Where(u=>u!=null).Select(u=>u.UnitGuid).ToArray()}).ToArray()};
            case "enqueue_technology":
            case "remove_technology":
            case "remove_technology_at":
            case "move_technology":
            case "clear_technologies":
                if(!EditableQueueToolHandler.ResearchObservation(view) ||
                    input.Meta.BridgeVersion!=view.Meta.BridgeVersion)return null;
                var tech=view.Technology;
                return new {cmd.ActionId,tech.QueueSource,tech.QueueObserved,tech.QueueViewerEmpireIndex,tech.ResearchStockExact,
                    Queue=tech.Queue.Select(x=>new{x.QueueIndex,x.DefinitionName,x.InvestedScienceExact}).ToArray(),
                    QueueConstraints=tech.QueueConstraints?.Select(x=>new{x.Parent,x.Child}).ToArray()};
            default:return CityOrderObservation.Select(view,cmd,input);
        }
    }
}
