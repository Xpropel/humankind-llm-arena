using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

internal static partial class ObservedDefenderRetreat
{
    // Optional observation only, called AFTER a same-turn, linked retreat receipt.
    // Do not feed this into Selection, order verification, movement or a new dispatch.
    private static string? GroupNotice(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        GameActionCommandDto cmd,OwnRetreatReceipt receipt)
    {
        if(!OwnFrame(before) || !OwnFrame(after) || !PlayerViewBoundary.SameFrameScope(before,after) ||
            before.Meta.EmpireGuid!=after.Meta.EmpireGuid || before.Meta.SandboxFrame>=after.Meta.SandboxFrame ||
            !(before.Meta.SeatObservationSequence<after.Meta.SeatObservationSequence) ||
            before.Meta.CapturedAtUtc>=after.Meta.CapturedAtUtc || cmd.ActionType!="retreat_battle" ||
            string.IsNullOrWhiteSpace(cmd.ActionId) || cmd.Parameters is not {Count:1} args ||
            receipt is not {BattleGuid:>0,OwnGroupRole:"Defender",GroupResult:"Defeat",VictoryType:"Retreat",NumberOfRounds:0} ||
            args.GetValueOrDefault("battleGuid")!=receipt.BattleGuid.ToString(CultureInfo.InvariantCulture) ||
            receipt.ObservedAtTurn!=after.Meta.Turn || receipt.SeenInFrame!=after.Meta.SandboxFrame ||
            before.Military?.ActiveBattles is not [{BattleGuid:>0,BattleType:"Normal",BattleState:"Confirmation",
                CurrentRound:-1,IsFinished:false,IsAmbush:false,DefenderMainArmyGuid:>0,DefenderConfirmationReady:false,
                NativeBattleIndex:null,ViewerBattleSlot:0,AttackerEmpireIndex:>=0,
                ViewerTurn:{ViewerRole:"Defender",OwnGroupRole:"Defender",BattleState:"Confirmation",CurrentTurn:0,
                    OwnContenderVerified:true,CanRetreatNow:true,PlayerControlEnabled:true,RequireManualBattles:true,
                    ForceAIControl:false,AutoDeploy:false,OwnConfirmationReady:false,OwnRetreatInProgress:null},
                Report:{Available:true,SimulationBattleState:"Confirmation",RoundCount:-1,Units:not null}} b] ||
            b.BattleGuid!=receipt.BattleGuid || b.DefenderEmpireIndex!=before.Meta.EmpireIndex ||
            b.ViewerTurn.EmpireIndex!=b.DefenderEmpireIndex || b.AttackerEmpireIndex==b.DefenderEmpireIndex ||
            b.DefenderMainArmyGuid==b.AttackerMainArmyGuid || !BattleViewerProjection.RetreatVisible(b,b.DefenderEmpireIndex) ||
            after.Military?.ActiveBattles is not {Count:0} || before.Military.RetainedBattleResults is not {Count:0} ||
            after.Military.RetainedBattleResults is not {Count:0})return null;

        ulong main=b.DefenderMainArmyGuid;
        var report=b.Report;
        if(report.DefenderEmpireIndex!=b.DefenderEmpireIndex || report.Defender is not {} group ||
            group.ArmyGuid!=main || group.LeaderEmpireIndex!=b.DefenderEmpireIndex ||
            !string.IsNullOrEmpty(group.Role) && group.Role!="Defender" || report.Units.Any(u=>u==null))return null;
        var units=report.Units.Where(u=>u.EmpireIndex==b.DefenderEmpireIndex).ToArray();
        if(units.Length<2 || units.Any(u=>u.ArmyGuid!=main || u.UnitGuid==0 || u.BattleUnitGuid==0 ||
            u.IsDead || !u.IsVisibleToViewer || u.BattleUnitState!="BeforeBattle" || u.HealthRatio is not (>0 and <=1) ||
            report.Units.Count(r=>r.UnitGuid==u.UnitGuid || r.BattleUnitGuid==u.BattleUnitGuid)!=1) ||
            report.Units.Any(u=>u.EmpireIndex!=b.DefenderEmpireIndex && u.ArmyGuid==main))return null;
        if(before.Military.ReportAcknowledgements?.Any(r=>r==null || r.ResultBattleGuid==b.BattleGuid)!=false ||
            after.Military.ReportAcknowledgements?.Any(r=>r==null)!=false ||
            after.Military.ReportAcknowledgements.Where(r=>r.ResultBattleGuid==b.BattleGuid).Take(2).ToArray() is not [var pin] ||
            !FieldIdentity.CurrentAck(after,pin) ||
            after.Military.ReportAcknowledgements.Count(r=>r.ReportId==pin.ReportId)!=1 ||
            BattlePin.Find(after,b.BattleGuid) is not {ParticipantVerdictNotificationId:>=0,Fields:{} f,Payload:{} p} note ||
            note.NotificationId!=receipt.NotificationId || f.GetValueOrDefault("OwnGroupRole")!="Defender" ||
            !p.TryGetValue("OwnGroupRole",out var role) || !(role is "Defender" ||
                role is JsonElement {ValueKind:JsonValueKind.String} label && label.GetString()=="Defender") ||
            f.GetValueOrDefault("DefenderUnits")!=units.Length.ToString(CultureInfo.InvariantCulture) ||
            f.GetValueOrDefault("DefenderDeadUnits")!="0")return null;

        if(GroupRoster(before,main,units,false,out _) is not {} a ||
            GroupRoster(after,main,units,true,out bool gap) is not {} z || a.TileIndex==z.TileIndex)return null;
        string marker=gap?" No matching map marker reported there.":" Matching map marker.";
        return FormattableString.Invariant($" Own roster | armyId={main}, same {units.Length} members | F{before.Meta.SandboxFrame} O{before.Meta.SeatObservationSequence} ({a.Column},{a.Row}) battle-locked | F{after.Meta.SandboxFrame} O{after.Meta.SeatObservationSequence} ({z.Column},{z.Row}) retreating, battle lock clear.{marker} Cause of position change unverified. Recheck military before acting.");
    }

    private static ArmyCompleteState? GroupRoster(EmpireCompleteHumanView v,ulong id,BattleReportUnitDto[] members,
        bool later,out bool gap)
    {
        gap=false;
        var m=v.Military;
        if(m.OwnArmies==null || m.OwnArmyCount!=m.OwnArmies.Count || m.OwnArmiesTotalCount!=m.OwnArmyCount ||
            m.VisibleForeignArmies==null || m.VisibleForeignArmyCount!=m.VisibleForeignArmies.Count ||
            m.VisibleForeignArmiesTotalCount!=m.VisibleForeignArmyCount ||
            m.OwnArmies.Any(x=>x?.Units==null || x.Units.Any(u=>u==null)) ||
            m.OwnSquadrons?.Any(x=>x?.Units==null || x.Units.Any(u=>u==null))!=false ||
            FieldIdentity.Army(v,id) is not {State:"Idle",NativeBattleIndex:null,IsAutoExplore:false,
                GoToDestinationTileIndex:null,GoToDestinationTurn:null,
                OwnCondition:{OwnRosterVerified:true,HasGoToAction:false,CanFurtherGoToAction:false}} own ||
            own.ViewerBattleSlot!=(later?(int?)null:0) || own.IsLocked != !later || own.OwnCondition.IsLockedByBattle != !later ||
            own.IsRetreating!=later || own.UnitsTotalCount!=members.Length || own.Units.Count!=members.Length ||
            m.OwnArmies.Any(x=>x!=own && (x.TileIndex==own.TileIndex || x.ViewerBattleSlot==0)) ||
            m.VisibleForeignArmies.Any(x=>x==null || x.ArmyGuid==id || x.TileIndex==own.TileIndex) ||
            !RouteDisclosure.CurrentCell(v,own.TileIndex) || FieldIdentity.Visible(v,own.TileIndex) is not {} cell ||
            own.Column!=cell.Column || own.Row!=cell.Row || own.TerritoryIndex<0 || own.TerritoryIndex!=cell.TerritoryIndex ||
            v.Map.ExploredHexTiles.Count(h=>h.Column==own.Column && h.Row==own.Row)!=1 ||
            v.Map.ExploredHexTiles.Any(h=>h!=cell && h.VisibleArmyGuid==id) ||
            cell.VisibleArmyGuid!=id && (!later || cell.VisibleArmyGuid!=0))return null;
        foreach(var member in members)
        {
            if(own.Units.Where(u=>u.UnitGuid==member.UnitGuid).Take(2).ToArray() is not [{HealthRatio:>0 and <=1} unit] ||
                !later && unit.HealthRatio!=member.HealthRatio ||
                m.OwnArmies.SelectMany(x=>x.Units).Count(u=>u.UnitGuid==member.UnitGuid)!=1 ||
                m.OwnSquadrons.SelectMany(x=>x.Units).Any(u=>u.UnitGuid==member.UnitGuid))return null;
        }
        gap=cell.VisibleArmyGuid==0;
        return own;
    }
}
