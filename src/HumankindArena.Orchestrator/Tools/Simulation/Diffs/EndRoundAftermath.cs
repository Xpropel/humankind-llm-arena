using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    /// <summary>Display an independently observed report only after end_round was verified.
    /// This method never authorizes an order or turns the loss of a battle row into a victory.</summary>
    internal static string EndRoundAftermath(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        BattleCompleteState battle)
    {
        if(!PlayerViewBoundary.SameFrameScope(before,after) || !IdentifiedObservation(before) ||
            before.Meta.BridgeVersion!=after.Meta.BridgeVersion || before.Meta.SandboxFrame>=after.Meta.SandboxFrame ||
            before.UnavailableSections?.Count!=0 || after.UnavailableSections?.Count!=0 ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
            battle?.ViewerTurn is not { OwnContenderVerified:true } own ||
            own.EmpireIndex!=before.Meta.EmpireIndex || own.BattleState!=battle.BattleState ||
            battle.BattleGuid==0 || before.Military?.ActiveBattles?.Count(b=>b?.BattleGuid==battle.BattleGuid)!=1 ||
            !before.Military.ActiveBattles.Contains(battle) ||
            after.Military?.ActiveBattles?.Any(b=>b==null || b.BattleGuid==battle.BattleGuid)!=false ||
            !BattlePin.Ready(before.EventsAndNotifications) || !BattlePin.Ready(after.EventsAndNotifications))return "";
        int seat=before.Meta.EmpireIndex;
        ulong id=battle.BattleGuid;
        var notice=ParticipantAftermath.Recent(after).Where(n=>n.Id==id).Take(2).ToArray();
        if(notice is not [var row] || row.IsThirdParty || row.FirstSeen!=after.Meta.Turn || !row.IsNewThisTurn ||
           row.OwnGroupRole!=own.OwnGroupRole || !row.SideLosses.HasValue || row.Rounds<0)return "";
        bool attacker=seat==battle.AttackerEmpireIndex && row.Attacker==seat && row.OwnGroupRole=="Attacker";
        bool defender=seat==battle.DefenderEmpireIndex && row.Defender==seat && row.OwnGroupRole=="Defender";
        if(attacker==defender || row.Attacker.HasValue && row.Attacker!=battle.AttackerEmpireIndex ||
            row.Defender.HasValue && row.Defender!=battle.DefenderEmpireIndex)return "";
        // A wildlife side can be intentionally absent from Fields. A current, verified
        // participant pin and the explicit pre-combat wildlife flag are both necessary.
        if((!row.Attacker.HasValue || !row.Defender.HasValue) &&
            !OfficialEnglishLocalization.ParticipantWildlife(before,attacker?battle.DefenderEmpireIndex:battle.AttackerEmpireIndex))
            return "";
        var pins=BattlePin.Active(after).Where(n=>n.NotificationId==row.Notification && n.ViewerEmpireIndex==seat &&
            n.ObservedAtTurn==after.Meta.Turn).Take(2).ToArray();
        if(pins.Length!=1 || before.EventsAndNotifications.RecentNotifications.Any(n=>
           n.NotificationId==row.Notification || n.Fields!=null && n.Fields.TryGetValue("BattleGUID",out string? text) &&
            ulong.TryParse(text,out ulong prior) && prior==id))return "";
        if(row.Resolution=="NoContest")
        {
            // Active deduplicates pins. Require a single original delivery for this neutral report.
            var reports=after.Military.ReportAcknowledgements;
            if(row.Result!="Unconfirmed" || row.VerdictNotice.HasValue ||
               pins[0].Turn is int created && created!=after.Meta.Turn ||
               after.Military.ActiveSieges?.Any(s=>s==null || s.BattleGuid==id)!=false ||
               reports==null || reports.Where(p=>p?.ResultBattleGuid==id).Take(2).ToArray() is not [var pin] ||
               !FieldOperationRules.CurrentAck(after,pin) || reports.Count(p=>p?.ReportId==pin.ReportId)!=1)
                return "";
        }
        else if(row.Result is not ("Victory" or "Defeat" or "Draw"))return "";
        return " "+row.Summary;
    }
}
