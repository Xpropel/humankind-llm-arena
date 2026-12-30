using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// A participant can receive the original BattleAftermath even when the
// opponent's identity was withheld. The player's own result does not depend
// on learning that identity. This is an observation frame, not an event clock.
internal sealed record OwnRetreatReceipt(ulong BattleGuid,int NotificationId,int ObservedAtTurn,
    int SeenInFrame,string OwnGroupRole,string VictoryType,string GroupResult,int NumberOfRounds)
{
    private static bool CompleteInbox(EmpireCompleteHumanView view)
    {
        var data=view.EventsAndNotifications;
        var rows=data?.RecentNotifications;
        return rows!=null && data!.NotificationCount==rows.Count && data.UnreadableNotificationCount==0 &&
            data.NotificationsTruncated==false && rows.All(n=>n!=null && n.NotificationId>=0 &&
                n.ViewerEmpireIndex==view.Meta.EmpireIndex && n.ObservedAtTurn==view.Meta.Turn) &&
            rows.Select(n=>n.NotificationId).Distinct().Count()==rows.Count;
    }

    private static bool NamesBattle(TurnNotificationDto n,ulong battle)
    {
        bool Match(string? raw)=>ulong.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out var n) && n==battle;
        return Match(n.Fields?.GetValueOrDefault("BattleGUID")) ||
            Match(Convert.ToString(n.Payload?.GetValueOrDefault("BattleGUID"),CultureInfo.InvariantCulture));
    }

    // These are two representations of one notification. Never pick whichever
    // one happens to fit the old selection when a payload is contradictory.
    private static bool Scalar(TurnNotificationDto n,string key,object expected)
    {
        if (n.Fields?.TryGetValue(key,out string? shown)!=true ||
            shown!=Convert.ToString(expected,CultureInfo.InvariantCulture) ||
            n.Payload?.TryGetValue(key,out var raw)!=true || raw==null)return false;
        if (raw is JsonElement x)return expected switch
        {
            int i=>x.ValueKind==JsonValueKind.Number && x.TryGetInt32(out var value) && value==i,
            ulong g=>x.ValueKind==JsonValueKind.Number && x.TryGetUInt64(out var value) && value==g,
            bool b=>x.ValueKind is JsonValueKind.True or JsonValueKind.False && x.GetBoolean()==b,
            string s=>x.ValueKind==JsonValueKind.String && x.GetString()==s,
            _=>false
        };
        return expected.Equals(raw);
    }

    private static bool BoundCore(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView input,EmpireCompleteHumanView current,BattleCompleteState old)
    {
        int me=input.Meta.EmpireIndex;
        string? role=old.AttackerEmpireIndex==me?"Attacker":old.DefenderEmpireIndex==me?"Defender":null;
        // PostOrderResponse.Valid is byte 1 in Amplitude.Mercury.Sandbox, independently
        // of the bridge's textual outcome. The ticket alone never completes a retreat.
        return role!=null && old.AttackerEmpireIndex!=old.DefenderEmpireIndex && old.CurrentRound is >=-1 &&
            old.BattleState is "Confirmation" or "Deployment" or "ContenderRound" &&
            old.ViewerTurn is {OwnContenderVerified:true,CanRetreatNow:true,CurrentTurn:>=0} t &&
            t.EmpireIndex==me && t.BattleState==old.BattleState && t.PlayerControlEnabled &&
            t.ViewerRole==role && t.OwnGroupRole is "Attacker" or "Defender" &&
            (t.OwnGroupRole==role || old.BattleType=="Siege") &&
            (old.BattleState!="ContenderRound" || old.CurrentRound>=0 && t.OwnRetreatInProgress==false) &&
            t.OwnRetreatInProgress!=true &&
            (old.BattleState=="Deployment" ? !old.IsFinished && t.DeploymentReady==false : BattleViewerProjection.RetreatVisible(old,me)) &&
            ReferenceEquals(old,TacticalGuard.Find(input,old.BattleGuid)) &&
            cmd.ActionType=="retreat_battle" && cmd.Parameters is {Count:1} &&
            ulong.TryParse(cmd.Parameters.GetValueOrDefault("battleGuid"),NumberStyles.None,CultureInfo.InvariantCulture,
                out ulong id) && id==old.BattleGuid && !string.IsNullOrWhiteSpace(cmd.ActionId) &&
            ticket.ActionId==cmd.ActionId && ticket.ActionType==cmd.ActionType && ticket.Succeeded &&
            ticket.OrderType=="OrderBattleRetreat" && ticket.OrderResponse=="Valid" &&
            ticket.PostOrderResponse=="Valid" && ticket.PostOrderResponseValue==1 &&
            !ticket.IsTimeout && string.IsNullOrEmpty(ticket.FailureCode) &&
            ticket.EngagementReceipt==null && ticket.ObservedEndRound==null && ticket.ObservedEndDeployment==null &&
            ticket.ObservedTargetDeath==null && ticket.ObservedTargetImpact==null &&
            ticket.ObservedBattleMove==null && ticket.ObservedWallBreach==null &&
            ticket.ObservedAirReport==null && ticket.ObservedBuyout==null &&
            ticket.ObservedDisband==null && ticket.ObservedPingAcknowledgement==null &&
            ticket.ObservedLicenseChange==null && ticket.SubmittedTargetKind==null && ticket.SubmittedTargetTile==null &&
            ticket.SubmittedVisibleSettlement==null && ticket.PathResultStatus==null &&
            input.Meta.BridgeVersion==current.Meta.BridgeVersion &&
            input.Meta.IsAlive && current.Meta.IsAlive && !input.Meta.WorldSeed.HasValue && !current.Meta.WorldSeed.HasValue &&
            input.Meta.Turn>=0 && input.Meta.SandboxFrame>=0 && current.Meta.SandboxFrame>input.Meta.SandboxFrame &&
            !string.IsNullOrWhiteSpace(input.Meta.LoadId) && !string.IsNullOrWhiteSpace(input.Meta.GameId) &&
            input.UnavailableSections?.Count==0 && current.UnavailableSections?.Count==0;
    }

    internal static bool Bound(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView input,EmpireCompleteHumanView current,BattleCompleteState old) =>
        BoundCore(cmd,ticket,input,current,old) && PlayerViewBoundary.SameFrameScope(input,current);

    internal static bool BoundForTurnBoundary(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView input,EmpireCompleteHumanView current,BattleCompleteState old) =>
        BoundCore(cmd,ticket,input,current,old) &&
        PlayerViewBoundary.NextTurnAfterReady(input,current,input.Meta.EmpireIndex,input.Meta.Turn,input.Meta.IsReady==true);

    // BattleLost also accompanies surrender. It can only corroborate an already
    // verified Retreat/Defeat report via the bridge's own same-event link.
    private static bool CompatibleVerdict(EmpireCompleteHumanView input,EmpireCompleteHumanView current,
        TurnNotificationDto report,int peer,bool siege,bool ambush)
    {
        if (report.ParticipantVerdictNotificationId is not int id)return true;
        var m=current.Meta;
        bool Contact(TurnMetaAndVictoryState state)=>DiplomaticViewerRules.KnowsMajor(state,peer) &&
            state.KnownFameStandings.Where(r=>r!=null && r.EmpireIndex==peer).Take(2).ToArray() is [{IsSelf:false}];
        var rows=current.EventsAndNotifications.RecentNotifications;
        if (m.BridgeVersion!=ArenaRelease.Current || peer<0 || peer==m.EmpireIndex ||
            m.NumberOfMajorEmpires!=input.Meta.NumberOfMajorEmpires || peer>=m.NumberOfMajorEmpires ||
            m.EmpireIndex>=m.NumberOfMajorEmpires || !Contact(input.Meta) || !Contact(m) ||
            input.EventsAndNotifications.RecentNotifications.Any(n=>n.NotificationId==id ||
                n.ParticipantVerdictNotificationId==id) || !BattleNoticeBinding.Consistent(m,rows))return false;
        // Consistent binds one battle, one delivery, both sides, dates and
        // flags. Cross-check the original typed payload, not just its labels.
        var lost=rows.SingleOrDefault(n=>n.NotificationId==id);
        return lost is {Category:"BattleLost",DataType:"BattleLostNotificationData",Fields:not null,Payload:not null} &&
            (!lost.Turn.HasValue || lost.Turn==m.Turn || (!report.IsNewThisTurn && lost.Turn==input.Meta.Turn)) &&
            !lost.Fields.ContainsKey("BattleGUID") && !lost.Payload.ContainsKey("BattleGUID") &&
            Scalar(lost,"OtherEmpireIndex",peer) && Scalar(lost,"IsRetreat",true) &&
            Scalar(lost,"IsSiege",siege) && Scalar(lost,"IsAmbush",ambush) &&
            int.TryParse(lost.Fields.GetValueOrDefault("MoralLoss"),NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,out int loss) && Scalar(lost,"MoralLoss",loss);
    }

    internal static OwnRetreatReceipt? Closed(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView input,EmpireCompleteHumanView current,BattleCompleteState old)
    {
        if (!Bound(cmd,ticket,input,current,old) || !CompleteInbox(input) || !CompleteInbox(current) ||
            current.Military?.ActiveBattles?.Any(b=>b==null || b.BattleGuid==old.BattleGuid)!=false ||
            input.Military.RetainedBattleResults?.Any(b=>b==null || b.BattleGuid==old.BattleGuid)!=false ||
            current.Military.RetainedBattleResults?.Any(b=>b==null || b.BattleGuid==old.BattleGuid)!=false)
            return null;
        var matches=current.EventsAndNotifications.RecentNotifications
            .Where(n=>NamesBattle(n,old.BattleGuid) && (n.Category=="BattleAftermath" ||
                n.DataType=="BattleAftermathNotificationData")).Take(2).ToArray();
        if (matches is not [var notice] || notice.Category!="BattleAftermath" ||
            notice.DataType!="BattleAftermathNotificationData" || !notice.IsNewThisTurn ||
            notice.FirstSeenTurn!=input.Meta.Turn || notice.Turn.HasValue && notice.Turn!=input.Meta.Turn ||
            !Scalar(notice,"BattleGUID",old.BattleGuid) || !Scalar(notice,"VictoryType","Retreat") ||
            input.EventsAndNotifications.RecentNotifications.Any(n=>n.NotificationId==notice.NotificationId ||
                NamesBattle(n,old.BattleGuid) && (n.Category=="BattleAftermath" || n.DataType=="BattleAftermathNotificationData")))
            return null;
        string role=old.ViewerTurn.OwnGroupRole;
        string other=role=="Defender"?"Attacker":"Defender";
        bool Posted(string key)=>notice.Fields.ContainsKey(key) || notice.Payload.ContainsKey(key);
        bool Count(string key,out int value)=>int.TryParse(notice.Fields.GetValueOrDefault(key),NumberStyles.None,
            CultureInfo.InvariantCulture,out value) && Scalar(notice,key,value);
        if (!Scalar(notice,role+"EmpireIndex",input.Meta.EmpireIndex) ||
            !Scalar(notice,role+"Result","Defeat") || Posted(other+"Result") ||
            !Count("NumberOfRounds",out int rounds) || !Count(role+"Units",out int nUnits) ||
            !Count(role+"DeadUnits",out int losses) || losses>nUnits ||
            !bool.TryParse(notice.Fields.GetValueOrDefault("WasSiege"),out var siege) || !Scalar(notice,"WasSiege",siege) ||
            !bool.TryParse(notice.Fields.GetValueOrDefault("WasAmbush"),out var ambush) || !Scalar(notice,"WasAmbush",ambush) ||
            old.BattleType=="Normal" && siege || old.BattleType=="Siege" && !siege ||
            old.IsAmbush.HasValue && old.IsAmbush!=ambush || old.BattleState=="Confirmation" && old.CurrentRound==-1 && rounds!=0)
            return null;
        // A sortie can swap the active group leaders. Do not substitute an
        // unrelated battle or use a redacted opponent field to infer its owner.
        int peer=old.AttackerEmpireIndex==input.Meta.EmpireIndex ? old.DefenderEmpireIndex : old.AttackerEmpireIndex;
        if (role!=old.ViewerTurn.ViewerRole && !siege ||
            Posted(other+"EmpireIndex") && (peer<0 || !Scalar(notice,other+"EmpireIndex",peer)) ||
            !CompatibleVerdict(input,current,notice,peer,siege,ambush))return null;
        return new(old.BattleGuid,notice.NotificationId,notice.ObservedAtTurn!.Value,current.Meta.SandboxFrame,
            role,notice.Fields["VictoryType"],notice.Fields[role+"Result"],rounds);
    }

    // Turn T -> T+1 retreat closure: requires a valid OrderBattleRetreat ticket bound
    // across NextTurnAfterReady AND either a verified RetainedBattleResults entry OR
    // a carried-over BattleAftermathNotificationData (FirstSeenTurn == T, VictoryType == "Retreat").
    internal static OwnRetreatReceipt? ClosedAcrossTurnBoundary(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView input,EmpireCompleteHumanView current,BattleCompleteState old)
    {
        if (!BoundForTurnBoundary(cmd,ticket,input,current,old) ||
            current.Military?.ActiveBattles?.Any(b=>b==null || b.BattleGuid==old.BattleGuid)!=false)
            return null;
        int me=input.Meta.EmpireIndex;
        string role=old.ViewerTurn.OwnGroupRole;

        // 1. Carried-over BattleAftermathNotificationData from Turn T (via BattlePinRetention)
        if (CompleteInbox(input) && CompleteInbox(current))
        {
            var matches=current.EventsAndNotifications.RecentNotifications
                .Where(n=>NamesBattle(n,old.BattleGuid) && (n.Category=="BattleAftermath" ||
                    n.DataType=="BattleAftermathNotificationData")).Take(2).ToArray();
            if (matches is [var notice] && notice.Category=="BattleAftermath" &&
                notice.DataType=="BattleAftermathNotificationData" &&
                ParticipantAftermath.HasFlagToken(notice.Flags,"UsedToBeDeletionLocked") &&
                (notice.FirstSeenTurn==input.Meta.Turn && !notice.IsNewThisTurn ||
                 notice.FirstSeenTurn==current.Meta.Turn && notice.IsNewThisTurn) &&
                (!notice.Turn.HasValue || notice.Turn==input.Meta.Turn ||
                 notice.IsNewThisTurn && notice.Turn==current.Meta.Turn) &&
                Scalar(notice,"BattleGUID",old.BattleGuid) && Scalar(notice,"VictoryType","Retreat") &&
                !input.EventsAndNotifications.RecentNotifications.Any(n=>n.NotificationId==notice.NotificationId ||
                    NamesBattle(n,old.BattleGuid) && (n.Category=="BattleAftermath" || n.DataType=="BattleAftermathNotificationData")))
            {
                string other=role=="Defender"?"Attacker":"Defender";
                bool Posted(string key)=>notice.Fields.ContainsKey(key) || notice.Payload.ContainsKey(key);
                bool Count(string key,out int value)=>int.TryParse(notice.Fields.GetValueOrDefault(key),NumberStyles.None,
                    CultureInfo.InvariantCulture,out value) && Scalar(notice,key,value);
                if (Scalar(notice,role+"EmpireIndex",me) && Scalar(notice,role+"Result","Defeat") &&
                    !Posted(other+"Result") && Count("NumberOfRounds",out int rounds) &&
                    Count(role+"Units",out int nUnits) && Count(role+"DeadUnits",out int losses) && losses<=nUnits &&
                    bool.TryParse(notice.Fields.GetValueOrDefault("WasSiege"),out var siege) && Scalar(notice,"WasSiege",siege) &&
                    bool.TryParse(notice.Fields.GetValueOrDefault("WasAmbush"),out var ambush) && Scalar(notice,"WasAmbush",ambush) &&
                    !(old.BattleType=="Normal" && siege) && !(old.BattleType=="Siege" && !siege) &&
                    (!old.IsAmbush.HasValue || old.IsAmbush==ambush) &&
                    !(old.BattleState=="Confirmation" && old.CurrentRound==-1 && rounds!=0))
                {
                    int peer=old.AttackerEmpireIndex==me ? old.DefenderEmpireIndex : old.AttackerEmpireIndex;
                    if (role!=old.ViewerTurn.ViewerRole && !siege ||
                        Posted(other+"EmpireIndex") && (peer<0 || !Scalar(notice,other+"EmpireIndex",peer)) ||
                        !CompatibleVerdict(input,current,notice,peer,siege,ambush))
                        return null;
                    return new(old.BattleGuid,notice.NotificationId,notice.ObservedAtTurn!.Value,current.Meta.SandboxFrame,
                        role,notice.Fields["VictoryType"],notice.Fields[role+"Result"],rounds);
                }
                return null;
            }
        }

        // 2. RetainedBattleResults entry from Turn T (via OwnBattleResultHistory)
        if (BattleResultHistory.Safe(current) &&
            input.Military?.RetainedBattleResults?.Any(r=>r!=null && r.BattleGuid==old.BattleGuid)!=true)
        {
            var retained=current.Military.RetainedBattleResults.Where(r=>
                r!=null && r.BattleGuid==old.BattleGuid && r.ObservedAtTurn==input.Meta.Turn &&
                r.ViewerEmpireIndex==me && r.GameId==input.Meta.GameId && r.LoadId==input.Meta.LoadId &&
                // History records the cleanup observation time.
                // A tie cannot establish order. Safe(current) already checks the upper bound.
                r.ObservedAtFrame is int observed && observed>input.Meta.SandboxFrame &&
                r.OwnGroupRole==role && r.VictoryType=="Retreat" && r.GroupResult=="Defeat" &&
                !(role!=old.ViewerTurn.ViewerRole && r.WasSiege!=true) &&
                !(old.BattleType=="Normal" && r.WasSiege==true) &&
                !(old.BattleType=="Siege" && r.WasSiege==false) &&
                (!old.IsAmbush.HasValue || r.WasAmbush==old.IsAmbush) &&
                !(old.BattleState=="Confirmation" && old.CurrentRound==-1 && r.NumberOfRounds!=0)).Take(2).ToArray();
            if (retained.Length==1)
            {
                var row=retained[0];
                return new(row.BattleGuid,row.NotificationId!.Value,row.ObservedAtTurn!.Value,current.Meta.SandboxFrame,
                    row.OwnGroupRole,row.VictoryType,row.GroupResult,row.NumberOfRounds!.Value);
            }
        }
        return null;
    }
}

public sealed partial class SimulationOrderToolHandler
{
    // Bound/BoundForTurnBoundary and SameBattleParticipant have identified our side.
    // A result phase names neither a withdrawing side nor the reason combat ended.
    private static bool OwnWithdrawalStarted(BattleCompleteState old,BattleCompleteState next) =>
        next.BattleState==old.ViewerTurn.OwnGroupRole+"Retreat" ||
        old.BattleState=="ContenderRound" && next.BattleState=="ContenderRound" &&
        old.ViewerTurn.OwnRetreatInProgress==false && next.ViewerTurn.OwnRetreatInProgress==true;

    private static (OrderOutcomeKind Outcome,string Feedback) VerifyRetreat(GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        BattleCompleteState old,BattleCompleteState? next)
    {
        var wait=(OrderOutcomeKind.PendingOrUnverified,
            "Your withdrawal is not verified. Check your battle and notification panels. Do not resubmit automatically.");
        if (!OwnRetreatReceipt.Bound(cmd,ticket,before,after,old))return wait;
        if (next==null)
        {
            var result=OwnRetreatReceipt.Closed(cmd,ticket,before,after,old);
            if (result==null)return wait;
            return (OrderOutcomeKind.Applied,
                $"Your new battle report confirms withdrawal from battle {result.BattleGuid}. "+
                $"Own group {result.OwnGroupRole}. Native result {result.GroupResult}, {result.VictoryType}. "+
                $"Reported rounds {result.NumberOfRounds}. [Stage=AftermathConfirmed; ReportPin=check_reports; AckOrder=separate; TurnRelease=separate]"+
                (ConsistentNativeResult(ticket) ? ObservedDefenderRetreat.Notice(before,after,cmd,result):""));
        }
        int me=before.Meta.EmpireIndex;
        if (IsSortieRoleSwapToSiege(before,after,old,next,me))
            return (OrderOutcomeKind.Applied,$"Your sortie withdrew back into siege {old.BattleGuid} (Phase={next.BattleState}).");
        if (next.IsFinished || !SameBattleParticipant(old,next,me) || next.ViewerTurn.OwnContenderVerified!=true ||
            next.ViewerTurn.CurrentTurn<old.ViewerTurn.CurrentTurn)return wait;
        return next.CurrentRound==old.CurrentRound && OwnWithdrawalStarted(old,next) ? (OrderOutcomeKind.Applied,
            $"Your side started withdrawing from battle {old.BattleGuid}. The final outcome and army destination are unverified. [Stage=RetreatInitiated; Aftermath=unverified; ReportPin=pending_check; AckOrder=not_issued; TurnRelease=separate]") : wait;
    }
}
