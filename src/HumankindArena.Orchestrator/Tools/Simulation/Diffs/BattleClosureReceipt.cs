using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Zero-false-positive closure evidence: NEVER equate `next == null` alone with success.
    // Requires a newly delivered ParticipantAftermath (same turn or T->T+1 carryover) OR a
    // verified RetainedBattleResults entry bound to this exact battle and seat.
    internal static bool HasClosedBattleResult(
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        BattleCompleteState old,out string closureSummary,
        string? requiredVictoryType=null,string? requiredGroupResult=null,
        bool requireSiege=false,int? eventFrame=null)
    {
        closureSummary=string.Empty;
        if (before?.Meta==null || after?.Meta==null || old?.ViewerTurn==null || old.BattleGuid==0UL ||
            after.Military?.ActiveBattles?.Any(b=>b==null || b.BattleGuid==old.BattleGuid)!=false)
            return false;

        bool Matches(string result,string kind,bool? siege,bool linked=false) =>
            (!requireSiege || siege==true) &&
            (requiredGroupResult==null && requiredVictoryType==null ||
             linked || ParticipantAftermath.HasDirectVerdict(result,kind)) &&
            (requiredVictoryType==null || kind==requiredVictoryType) &&
            (requiredGroupResult==null || result==requiredGroupResult);

        // 1. Same-turn newly closed BattleAftermath notification
        if (before.Meta.Turn==after.Meta.Turn &&
            ParticipantAftermath.NewlyClosed(before,after,old) is {} sameTurn)
        {
            if (Matches(sameTurn.Result,sameTurn.Resolution,sameTurn.Siege,sameTurn.VerdictNotice.HasValue))
            {
                closureSummary=sameTurn.Summary;
                return true;
            }
            return false;
        }

        // 2. Turn T -> T+1 boundary closure (carried-over aftermath notification OR RetainedBattleResults)
        if (after.Meta.Turn==before.Meta.Turn+1)
        {
            int me=before.Meta.EmpireIndex;
            var priorNotes=before.EventsAndNotifications?.RecentNotifications;
            bool HadPriorBattleNote(int notifId,ulong battleGuid) => priorNotes==null || priorNotes.Any(n=>n!=null &&
                (n.NotificationId==notifId || n.Fields!=null && n.Fields.TryGetValue("BattleGUID",out var raw) &&
                 ulong.TryParse(raw,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var g) && g==battleGuid));

            var carried=ParticipantAftermath.Recent(after).FirstOrDefault(r=>
                r.Id==old.BattleGuid && r.UsedToBeDeletionLocked &&
                (r.FirstSeen==before.Meta.Turn && !r.IsNewThisTurn ||
                 r.FirstSeen==after.Meta.Turn && r.IsNewThisTurn) &&
                (r.IsThirdParty
                    ? old.ViewerTurn.EmpireIndex==me && old.ViewerTurn.ViewerRole=="Reinforcement" &&
                      old.ViewerTurn.OwnContenderVerified==true && old.ViewerTurn.OwnGroupRole==r.OwnGroupRole
                    : r.Attacker.HasValue && r.Defender.HasValue &&
                      (r.Attacker.Value==old.AttackerEmpireIndex && r.Defender.Value==old.DefenderEmpireIndex ||
                       r.Siege && r.Defender.Value==old.AttackerEmpireIndex && r.Attacker.Value==old.DefenderEmpireIndex &&
                       before.Military?.ActiveSieges?.Count(s=>s!=null && s.BattleGuid==old.BattleGuid &&
                           s.SiegeState=="Sortie" && s.BesiegerEmpireIndex==r.Attacker.Value &&
                           s.DefenderEmpireIndex==r.Defender.Value)==1)));
            if (carried!=null && !HadPriorBattleNote(carried.Notification,old.BattleGuid))
            {
                if (Matches(carried.Result,carried.Resolution,carried.Siege,carried.VerdictNotice.HasValue))
                {
                    closureSummary=carried.Summary;
                    return true;
                }
                return false;
            }

            if (BattleResultHistory.Safe(after) &&
                before.Military?.RetainedBattleResults?.Any(r=>r!=null && r.BattleGuid==old.BattleGuid)!=true)
            {
                var retained=after.Military.RetainedBattleResults.Where(r=>
                    r!=null && r.BattleGuid==old.BattleGuid && r.ObservedAtTurn==before.Meta.Turn &&
                    r.ViewerEmpireIndex==me && r.GameId==before.Meta.GameId && r.LoadId==before.Meta.LoadId &&
                    // Cleanup cannot predate a witnessed order event or establish order on the input frame.
                    (!ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) || before.Meta.SandboxFrame>=0 &&
                     r.ObservedAtFrame>before.Meta.SandboxFrame && (!eventFrame.HasValue || r.ObservedAtFrame>=eventFrame)) &&
                    r.OwnGroupRole==old.ViewerTurn.OwnGroupRole).Take(2).ToArray();
                if (retained.Length==1)
                {
                    var row=retained[0];
                    if (Matches(row.GroupResult,row.VictoryType,row.WasSiege))
                    {
                        string outcome=ParticipantAftermath.DescribeUnlinkedOutcome(row.GroupResult,row.VictoryType);
                        closureSummary=$"Battle {row.BattleGuid} closed | {outcome}, rounds={row.NumberOfRounds}, siege={row.WasSiege}, observed T{row.ObservedAtTurn}.";
                        return true;
                    }
                    return false;
                }
            }
        }
        return false;
    }
}
