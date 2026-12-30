using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// No order gate uses this projection. A withheld attacker is never resolved.
internal static partial class ObservedDefenderRetreat
{
    private static bool OwnFrame(EmpireCompleteHumanView v) =>
        v?.Meta is {IsAlive:true,WorldSeed:null,EmpireGuid:>0,EmpireIndex:>=0,Turn:>0,
            WorldWidth:>0,WorldHeight:>0,SeatObservationSequence:>0,SandboxFrame:>=0,BridgeVersion:"0.6.20"} m &&
        m.CapturedAtUtc!=default && !string.IsNullOrWhiteSpace(m.GameId) && !string.IsNullOrWhiteSpace(m.LoadId) &&
        (long)m.WorldWidth*m.WorldHeight<=int.MaxValue && v.UnavailableSections is {Count:0};

    private static ArmyCompleteState? Roster(EmpireCompleteHumanView v,ulong army,ulong member,bool later)
    {
        if(FieldIdentity.Army(v,army) is not {State:"Idle",IsAutoExplore:false,UnitsTotalCount:1,
                GoToDestinationTileIndex:null,GoToDestinationTurn:null,
                OwnCondition:{OwnRosterVerified:true,HasGoToAction:false,CanFurtherGoToAction:false}} a ||
           a.IsLocked != !later || a.OwnCondition.IsLockedByBattle != !later || a.IsRetreating!=later ||
           a.Units is not [{UnitGuid:>0,HealthRatio:>0 and <=1} unit] || unit.UnitGuid!=member ||
           !RouteDisclosure.CurrentCell(v,a.TileIndex) || FieldIdentity.Visible(v,a.TileIndex) is not {} cell ||
           a.Column!=cell.Column || a.Row!=cell.Row || a.TerritoryIndex<0 || a.TerritoryIndex!=cell.TerritoryIndex ||
           v.Map.ExploredHexTiles.Count(h=>h.Column==cell.Column && h.Row==cell.Row)!=1 ||
           cell.VisibleArmyGuid!=army && (!later || cell.VisibleArmyGuid!=0) ||
           v.Map.ExploredHexTiles.Any(h=>h!=cell && h.VisibilityState=="LiveVisible" && h.VisibleArmyGuid==army) ||
           v.Military.OwnArmies.Any(b=>b==null || b!=a && (b.TileIndex==a.TileIndex || b.Units==null ||
               b.Units.Any(x=>x==null || x.UnitGuid==member))) ||
           v.Military.OwnSquadrons?.Any(s=>s?.Units==null || s.Units.Any(x=>x==null || x.UnitGuid==member))!=false ||
           v.Military.VisibleForeignArmies?.Any(b=>b==null || b.TileIndex==a.TileIndex || b.ArmyGuid==army)!=false)return null;
        return a;
    }

    private static ArmyCompleteState? Input(EmpireCompleteHumanView v,GameActionCommandDto cmd,out BattleCompleteState? prior,bool closedReport=false)
    {
        prior=null;
        if(!OwnFrame(v) || cmd.ActionType!="retreat_battle" || string.IsNullOrWhiteSpace(cmd.ActionId) ||
           cmd.Parameters is not {Count:1} p ||
           v.Military?.ActiveBattles is not [{BattleGuid:>0,BattleType:"Normal",BattleState:"Confirmation",CurrentRound:-1,
               IsAmbush:false,IsFinished:false,DefenderConfirmationReady:false,DefenderMainArmyGuid:>0} b] ||
           b.AttackerEmpireIndex!=-1 && (!closedReport || b.AttackerEmpireIndex<0 || b.AttackerEmpireIndex==v.Meta.EmpireIndex) ||
           p.GetValueOrDefault("battleGuid")!=b.BattleGuid.ToString(CultureInfo.InvariantCulture) ||
           b.DefenderEmpireIndex!=v.Meta.EmpireIndex || b.ViewerTurn is not {OwnContenderVerified:true,
               OwnGroupRole:"Defender",ViewerRole:"Defender",CurrentTurn:0,BattleState:"Confirmation",
               PlayerControlEnabled:true,RequireManualBattles:true,ForceAIControl:false,AutoDeploy:false,
               CanRetreatNow:true,OwnRetreatInProgress:null,OwnConfirmationReady:false} t ||
           t.EmpireIndex!=v.Meta.EmpireIndex || !BattleViewerProjection.RetreatVisible(b,t.EmpireIndex) ||
           b.Report is not {Available:true,SimulationBattleState:"Confirmation",RoundCount:-1,Units:{} rows} ||
           rows.Any(u=>u==null) || rows.Where(u=>u.EmpireIndex==t.EmpireIndex).Take(2).ToArray() is not
               [{BattleUnitGuid:>0,UnitGuid:>0,BattleUnitState:"BeforeBattle",IsVisibleToViewer:true,IsDead:false} own] ||
           own.ArmyGuid!=b.DefenderMainArmyGuid || rows.Count(u=>u.UnitGuid==own.UnitGuid || u.BattleUnitGuid==own.BattleUnitGuid)!=1 ||
           Roster(v,own.ArmyGuid,own.UnitGuid,false) is not {} source || source.Units[0].HealthRatio!=own.HealthRatio)return null;
        prior=b;
        return source;
    }

    // Input only, before any returned state is considered. No map coordinates,
    // opponent, target unit or report identifiers enter the order journal.
    internal static object? Selection(EmpireCompleteHumanView v,GameActionCommandDto cmd)
    {
        if(Input(v,cmd,out var b)==null || b==null)return null;
        var t=b.ViewerTurn;
        return new {OwnBattle=new {b.BattleGuid,t.EmpireIndex,t.ViewerRole,t.OwnGroupRole,t.OwnContenderVerified,
            b.BattleState,t.CurrentTurn,b.CurrentRound,b.IsFinished,t.PlayerControlEnabled,t.RequireManualBattles,
            t.ForceAIControl,t.AutoDeploy,t.OwnConfirmationReady,t.CanRetreatNow,t.OwnRetreatInProgress}};
    }

    // Called only after OwnRetreatReceipt.Closed has bound a fresh report
    // to this valid withdrawal ticket. A roster position is not a new marker.
    internal static string Notice(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        GameActionCommandDto cmd,OwnRetreatReceipt receipt)
    {
        if(GroupNotice(before,after,cmd,receipt) is {} group)return group;
        if(Input(before,cmd,out var b,closedReport:true) is not {} old || b==null || !OwnFrame(after) ||
           !PlayerViewBoundary.SameFrameScope(before,after) || before.Meta.EmpireGuid!=after.Meta.EmpireGuid ||
           before.Meta.SandboxFrame>=after.Meta.SandboxFrame || !(after.Meta.SeatObservationSequence>before.Meta.SeatObservationSequence) ||
           before.Meta.CapturedAtUtc>=after.Meta.CapturedAtUtc || after.Military?.ActiveBattles is not {Count:0} ||
           receipt is not {OwnGroupRole:"Defender",GroupResult:"Defeat",VictoryType:"Retreat",NumberOfRounds:0} ||
           receipt.BattleGuid!=b.BattleGuid || receipt.SeenInFrame!=after.Meta.SandboxFrame ||
           receipt.ObservedAtTurn!=after.Meta.Turn ||
           after.EventsAndNotifications?.RecentNotifications?.Where(n=>n?.NotificationId==receipt.NotificationId)
               .Take(2).ToArray() is not [{ParticipantVerdictNotificationId:var link,Fields:{} f,Payload:{} payload}] ||
           // Closed already validated the pair, both payloads, participant and clocks.
           // Keep the withheld case unchanged. A known peer needs a directly linked retreat result.
           (b.AttackerEmpireIndex==-1
              ? link!=null || f.ContainsKey("AttackerEmpireIndex") || payload.ContainsKey("AttackerEmpireIndex")
              : link is not >=0 || !f.ContainsKey("AttackerEmpireIndex") || !payload.ContainsKey("AttackerEmpireIndex")) ||
           f.GetValueOrDefault("OwnGroupRole")!="Defender" || !payload.TryGetValue("OwnGroupRole",out var role) ||
           !(role is string text && text=="Defender" || role is JsonElement {ValueKind:JsonValueKind.String} key &&
               key.GetString()=="Defender") || f.GetValueOrDefault("DefenderUnits")!="1" ||
           f.GetValueOrDefault("DefenderDeadUnits")!="0" ||
           Roster(after,old.ArmyGuid,old.Units[0].UnitGuid!.Value,true) is not {} now || now.TileIndex==old.TileIndex)return "";
        string marker=FieldIdentity.Visible(after,now.TileIndex).VisibleArmyGuid==0
            ? $" No army marker at ({now.Column},{now.Row})." : "";
        return $" Own roster F{before.Meta.SandboxFrame} -> F{after.Meta.SandboxFrame} | armyId={old.ArmyGuid} "+
               $"({old.Column},{old.Row}) -> ({now.Column},{now.Row}), now retreating. Battle lock cleared."+
               marker+" Refresh view_panel(tab=\"military\") before acting.";
    }
}
