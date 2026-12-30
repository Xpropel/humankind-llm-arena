using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The destination and Formation UI flags can come from different publications.
    // A new defensive assignment can veto a route claim. It never proves the requested attack.
    private static string? ConflictingApproachDefense(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,ArmyCompleteState first,ArmyCompleteState last,int tile)
    {
        var a=before.Meta;var z=after.Meta;int seat=a.EmpireIndex;ulong actor=first.ArmyGuid;
        if(a.BridgeVersion!="0.6.20" || z.BridgeVersion!=a.BridgeVersion || cmd.ActionType!="goto_and_create_battle" ||
            ticket.SubmittedTargetKind!="Army" || last.OwnCondition is not {HasGoToAction:null,IsLockedByBattle:null})
            return null;
        var battles=after.Military.ActiveBattles;
        var defense=battles.Where(x=>x is {BattleGuid:>0,IsFinished:false} &&
            x.DefenderEmpireIndex==seat && x.DefenderMainArmyGuid==actor &&
            !before.Military.ActiveBattles.Any(old=>old?.BattleGuid==x.BattleGuid)).Take(2).ToArray();
        if(defense.Length==0)return null;

        const string caution="Do not resend. Requested approach and combat unverified. Check the military panel.";
        if(!BoundNativeChange(cmd,ticket,"OrderGoToAndCreateBattle",before,after) || !ConsistentNativeResult(ticket) ||
            ticket.SubmittedTargetTile!=tile || ticket.SubmittedVisibleSettlement is >0 ||
            ticket.ValidationStatus!=null || ticket.ValidationFrame!=null || ticket.ValidationReadings is {Count:>0} ||
            !int.TryParse(cmd.Parameters.GetValueOrDefault("maxTurns"),NumberStyles.None,CultureInfo.InvariantCulture,out int limit) ||
            limit<=0 || !IdentifiedObservation(before) || !a.IsAlive || !z.IsAlive || a.WorldSeed!=null || z.WorldSeed!=null ||
            a.EmpireGuid==0 || a.EmpireGuid!=z.EmpireGuid || a.NumberOfMajorEmpires!=z.NumberOfMajorEmpires ||
            seat>=a.NumberOfMajorEmpires || a.Turn<=0 || a.CapturedAtUtc==default ||
            z.CapturedAtUtc<=a.CapturedAtUtc || a.SeatObservationSequence is not >0 ||
            !(z.SeatObservationSequence>a.SeatObservationSequence))return caution;

        const string accepted="Attack order accepted. ";
        if(first is not {IsLocked:false,ViewerBattleSlot:null,NativeBattleIndex:null,OwnCondition.IsLockedByBattle:false} ||
            last is not {IsLocked:true,ViewerBattleSlot:int slot,NativeBattleIndex:null,OwnCondition.BattleRole:"MainParticipant"} ||
            slot<0 || slot>=battles.Count || defense is not [var b] || !ReferenceEquals(battles[slot],b) ||
            b.BattleState!="Confirmation" || b.ViewerBattleSlot!=slot || b.NativeBattleIndex!=null || b.BattleType!="Normal" || b.IsAmbush!=false ||
            b.CurrentRound!=-1 || b.AttackerEmpireIndex==seat || b.DefenderConfirmationReady!=false ||
            b.AttackerMainArmyGuid==actor || !string.IsNullOrEmpty(b.OwnEngagementReceipt) ||
            b.ViewerTurn is not {ViewerRole:"Defender",OwnGroupRole:"Defender"} ||
            !ManualBattleWindow.Published(after,b,seat,a.GameId,a.LoadId,a.Turn) ||
            battles.Count(x=>x==null || x.ViewerBattleSlot==slot || x.DefenderMainArmyGuid==actor || x.AttackerMainArmyGuid==actor)!=1 ||
            !MovementCellsMatch(a,z,first,last,tile) || !SameMovementRoster(first,last) ||
            !Unique(before,first) || !Unique(after,last) ||
            first.Units.Any(u=>!last.Units.Any(x=>x.UnitGuid==u.UnitGuid && x.DefinitionName==u.DefinitionName)) ||
            b.Report is not {Available:true,SimulationBattleState:"Confirmation",RoundCount:-1,Units:{} rows} r ||
            r.DefenderEmpireIndex!=seat || r.AttackerEmpireIndex!=b.AttackerEmpireIndex ||
            rows.Count(u=>u?.EmpireIndex==seat && u.ArmyGuid==actor)!=last.Units.Count ||
            last.Units.Any(u=>rows.Where(x=>x?.EmpireIndex==seat && x.UnitGuid==u.UnitGuid).Take(2).ToArray() is not
                [{IsVisibleToViewer:true,IsDead:false,BattleUnitGuid:>0,BattleUnitState:"BeforeBattle"} who] ||
                who.ArmyGuid!=actor || who.DefinitionName!=u.DefinitionName ||
                rows.Count(x=>x?.EmpireIndex==seat && x.BattleUnitGuid==who.BattleUnitGuid)!=1))
            return accepted+caution;
        return accepted+caution+"\nYour army is listed as locked and as the main defender.";

        static bool Unique(EmpireCompleteHumanView v,ArmyCompleteState own) =>
            v.Military.OwnArmyCount==v.Military.OwnArmies.Count && v.Military.OwnArmiesTotalCount==v.Military.OwnArmyCount &&
            own.OwnCondition?.OwnRosterVerified==true && own.UnitsTotalCount==own.Units.Count &&
            own.Units.All(u=>u.UnitGuid is ulong id && !string.IsNullOrWhiteSpace(u.DefinitionName) &&
                ViewerUnitFacts.TryLocate(v,id,out var stack,out _) && stack==own &&
                v.Military.OwnSquadrons?.All(s=>s!=null && s.SquadronGuid!=own.ArmyGuid &&
                    s.Units?.All(x=>x?.UnitGuid!=id)==true)==true);
    }
}
