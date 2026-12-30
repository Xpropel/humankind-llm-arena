using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal sealed partial class PreparationOrder
{
    // The held plan must identify the seat, battle and choice. No model or
    // previous handoff can supply an additional order or opt into resolution.
    internal string? FieldChoice => Tool=="battle_command" && Args.GetValueOrDefault("action")=="retreat" ? "retreat" :
        MilitaryOrderArguments.AutomationRequested(Tool,Args) ? "instant" : null;

    private bool IsolatedFieldChoice(ScenarioPlan? plan) =>
        plan?.AtHandoff is {Count:1 or 2} && ReferenceEquals(plan.AtHandoff[0],this) &&
        (plan.AtHandoff.Count==1 || FieldChoice=="retreat" && Args.Count==2 &&
            plan.AtHandoff[1] is {} pin && pin.Seat==Seat && pin.SelectedBattlePin() is ulong battle &&
            Args.GetValueOrDefault("battleId")==battle.ToString(CultureInfo.InvariantCulture) &&
            pin.HeldBattlePin(plan,plan.TargetTurn)) && plan.BeforeHandoff?.Count==0 &&
        plan.NewGame==null && !string.IsNullOrWhiteSpace(plan.SourceFile) && plan.SourceSha256 is {Length:64} &&
        plan.SourceSha256.All(Uri.IsHexDigit) && plan.Players==null;

    internal static void ValidateFieldChoices(ScenarioPlan plan,bool playerRun=false)
    {
        if (playerRun && plan.AtHandoff.Any(s=>s.Tool=="acknowledge_report"))
            throw new InvalidDataException("A controlled pin test cannot hand over this branch to a model.");
        if (plan.AtHandoff.Any(s=>s.FieldChoice!=null && (playerRun || !s.IsolatedFieldChoice(plan))))
            throw new InvalidDataException("Use one explicit field choice on a hash-checked operator save copy without a player run.");
    }

    internal bool CanChooseFieldBattle(EmpireCompleteHumanView v)
    {
        if (Tool!="battle_command" || FieldChoice==null ||
            !ulong.TryParse(Args.GetValueOrDefault("battleId"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
            id==0 || Args.Count!=2 || v.Meta.EmpireIndex!=Seat || !v.Meta.IsAlive ||
            !PlayerViewBoundary.SupportsLiveOrders(v.Meta.BridgeVersion) || v.UnavailableSections?.Count!=0 ||
            Turn!=-1 && Turn!=v.Meta.Turn || v.Military.ActiveSieges?.All(s=>s!=null && s.BattleGuid!=id)!=true ||
            v.Military.ActiveBattles.Count(b=>b?.BattleGuid==id)!=1 ||
            TacticalGuard.Find(v,id) is not { IsFinished:false, IsAmbush:false, BattleState:"Confirmation" } b ||
            b.AttackerEmpireIndex<0 || b.DefenderEmpireIndex<0 || b.AttackerEmpireIndex==b.DefenderEmpireIndex ||
            b.ViewerTurn is not { OwnContenderVerified:true, PlayerControlEnabled:true, ForceAIControl:false,
                OwnConfirmationReady:false, BattleState:"Confirmation" } turn || turn.EmpireIndex!=Seat ||
            !EmpireTurnToolSession.CombatInputAllowed(Tool,Args,v))return false;
        string? side=b.AttackerEmpireIndex==Seat?"Attacker":b.DefenderEmpireIndex==Seat?"Defender":null;
        if (side==null || turn.ViewerRole!=side || turn.OwnGroupRole!=side)return false;
        return FieldChoice=="retreat" ? turn.CanRetreatNow==true :
            BattleViewerProjection.InstantPreferenceVisible(b,Seat);
    }

    private bool MatchingFieldOrder(EmpireCompleteHumanView before,string callId,ToolProcessOutcome result)
    {
        if (string.IsNullOrWhiteSpace(callId) || !result.Succeeded || result.ErrorCode=="PendingOrUnverified" ||
            result.AuditedActions.Count!=1 || before.Meta.EmpireIndex!=Seat || before.UnavailableSections?.Count!=0 ||
            !PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) ||
            !PlayerViewBoundary.SameFrameScope(before,result.UpdatedView) ||
            result.UpdatedView.Meta.BridgeVersion!=before.Meta.BridgeVersion ||
            result.UpdatedView.Meta.SandboxFrame<=before.Meta.SandboxFrame || result.UpdatedView.UnavailableSections?.Count!=0)
            return false;
        var (cmd,ticket)=result.AuditedActions[0];
        var (error,expected)=SimulationOrderToolHandler.TranslateToBridgeCommand(callId,Tool,new(Args),before);
        if (error!=null || expected==null || cmd.ActionType!=expected.ActionType || cmd.ActionId!=callId ||
            cmd.Parameters.Count!=expected.Parameters.Count ||
            !expected.Parameters.All(kv=>cmd.Parameters.GetValueOrDefault(kv.Key)==kv.Value) ||
            ticket.ActionType!=cmd.ActionType || ticket.ActionId!=callId || ticket.OutcomeKind!=OrderOutcomeKind.Applied ||
            !ticket.Succeeded || ticket.IsTimeout || ticket.OrderResponse!="Valid" || ticket.PostOrderResponse!="Valid")
            return false;
        return SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat,cmd,ticket,before,result.UpdatedView)
            .Outcome==OrderOutcomeKind.Applied;
    }

    internal bool SameFieldChoice(EmpireCompleteHumanView before,string callId,ToolProcessOutcome result) =>
        CanChooseFieldBattle(before) && MatchingFieldOrder(before,callId,result) &&
        SameBattleChoice(result.AuditedActions[0].Cmd) && result.AuditedActions[0].Res.OrderType==
            (FieldChoice=="retreat"?"OrderBattleRetreat":"OrderBattleSetInstantResolve");

    internal bool SameEngagement(EmpireCompleteHumanView before,string callId,ToolProcessOutcome result)
    {
        if (Tool!="attack" || !MatchingFieldOrder(before,callId,result))return false;
        var (cmd,ticket)=result.AuditedActions[0];
        if (ticket.OrderType!=(Args["mode"]=="move"?"OrderGoToAndCreateBattle":"OrderCreateBattle") ||
            !ulong.TryParse(cmd.Parameters.GetValueOrDefault("attackerArmyGuid"),out var army) ||
            !ulong.TryParse(cmd.Parameters.GetValueOrDefault("targetGuid"),out var target) ||
            !int.TryParse(cmd.Parameters.GetValueOrDefault("tileIndex"),out var tile) ||
            ticket.SubmittedTargetTile!=tile || FieldIdentity.Visible(before,tile) is not {} hex)return false;
        var after=result.UpdatedView;
        bool NewBattle(BattleCompleteState b)=>b.BattleGuid!=0 && b.ViewerTurn?.EmpireIndex==Seat &&
            b.AttackerEmpireIndex==Seat && b.AttackerMainArmyGuid==army &&
            !before.Military.ActiveBattles.Any(old=>old.BattleGuid==b.BattleGuid);
        if (ticket.SubmittedTargetKind is "District" or "MainBorough")
            return FieldChoice==null && hex.VisibleDistrictGuid==target &&
                after.Military.ActiveBattles.Count(b=>NewBattle(b) && after.Military.ActiveSieges.Any(s=>
                    s.BattleGuid==b.BattleGuid && (!ticket.SubmittedVisibleSettlement.HasValue ||
                    s.SettlementGuid==ticket.SubmittedVisibleSettlement)))==1;
        // An accepted GoToAndCreateBattle can mean movement alone, even when a
        // different battle has just appeared. A field experiment needs the actual
        // same-turn pair token on a new participant row or a unique own aftermath.
        if (ticket.SubmittedTargetKind!="Army" || FieldIdentity.VisibleForeignArmy(before,tile) is not {} foe ||
            foe.ArmyGuid!=target || !Guid.TryParseExact(ticket.EngagementReceipt,"N",out var token) || token==Guid.Empty ||
            before.Military.ActiveBattles.Any(b=>b.OwnEngagementReceipt==ticket.EngagementReceipt) ||
            before.EventsAndNotifications.RecentNotifications.Any(n=>n.EngagementReceipt==ticket.EngagementReceipt))return false;
        var matches=after.Military.ActiveBattles.Where(b=>b.OwnEngagementReceipt==ticket.EngagementReceipt).Take(2).ToArray();
        if (matches.Length==0)
            return ParticipantAftermath.DirectResult(before,after,ticket,foe.OwnerEmpireIndex)!=null;
        return matches.Length==1 && NewBattle(matches[0]) && !matches[0].IsFinished && matches[0].IsAmbush==false &&
            matches[0].DefenderEmpireIndex==foe.OwnerEmpireIndex &&
            (matches[0].DefenderMainArmyGuid==0 || matches[0].DefenderMainArmyGuid==target) &&
            !after.EventsAndNotifications.RecentNotifications.Any(n=>n.EngagementReceipt==ticket.EngagementReceipt);
    }
}
