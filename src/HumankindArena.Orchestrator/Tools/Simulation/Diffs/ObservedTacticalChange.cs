using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Called after the existing verifier has accepted the order. This is an
    // observation, not a substitute for the ticket or an attribution of damage.
    internal static string ObservedTacticalChange(GameActionCommandDto cmd, EmpireCompleteHumanView before,
        EmpireCompleteHumanView after)
    {
        if(cmd.ActionType is not ("battle_tactical" or "confirm_battle") || cmd.Parameters==null ||
           !PlayerViewBoundary.SameFrameScope(before,after) || !IdentifiedObservation(before) ||
           before.Meta.BridgeVersion!=after.Meta.BridgeVersion || after.Meta.SandboxFrame<=before.Meta.SandboxFrame ||
           before.UnavailableSections?.Count!=0 || after.UnavailableSections?.Count!=0 ||
           !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
           !ulong.TryParse(cmd.Parameters.GetValueOrDefault("battleGuid"),NumberStyles.None,
               CultureInfo.InvariantCulture,out var battle) || battle==0)return "";
        int seat=before.Meta.EmpireIndex;
        BattleCompleteState? Get(EmpireCompleteHumanView v)
        {
            var found=v.Military?.ActiveBattles?.Where(b=>b?.BattleGuid==battle).Take(2).ToArray();
            return found is [var b] && TacticalGuard.Participant(b,seat) && b.ViewerTurn?.EmpireIndex==seat &&
                b.ViewerTurn.BattleState==b.BattleState && b.Report?.Units!=null?b:null;
        }
        if(Get(before) is not {} a || Get(after) is not {} b)return "";
        var changes=new List<string>();
        ulong.TryParse(cmd.Parameters.GetValueOrDefault("battleUnitGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong selected);
        string? operation=cmd.Parameters.GetValueOrDefault("operation");
        ulong partner=operation==TacticalRules.Swap ? VisibleDeploymentSwapPartner(cmd,before,after,a,b) : 0;
        bool Located(BattleReportUnitDto u)
        {
            int w=after.Meta.WorldWidth;
            return w>0 && u.TileIndex>=0 && u.TileIndex<(long)w*after.Meta.WorldHeight &&
                !u.IsUndeployed && !u.IsDead && u.Column==u.TileIndex%w && u.Row==u.TileIndex/w;
        }
        static string Hp(float ratio)=>((decimal)ratio*100m).ToString("0.###",CultureInfo.InvariantCulture)+"%";
        foreach(var u in b.Report.Units.Where(u=>u!=null && u.IsVisibleToViewer && u.EmpireIndex==seat &&
            u.BattleUnitGuid!=0).OrderByDescending(u=>u.BattleUnitGuid==selected).ThenByDescending(u=>u.BattleUnitGuid==partner).ThenBy(u=>u.BattleUnitGuid))
        {
            if(b.Report.Units.Count(x=>x?.BattleUnitGuid==u.BattleUnitGuid)!=1)continue;
            var earlier=a.Report.Units.Where(x=>x?.BattleUnitGuid==u.BattleUnitGuid).Take(2).ToArray();
            if(earlier is not [var old] || !old.IsVisibleToViewer || old.EmpireIndex!=seat ||
                old.UnitGuid!=u.UnitGuid || old.ArmyGuid!=u.ArmyGuid || old.DefinitionName!=u.DefinitionName)continue;
            string display="";
            if((u.BattleUnitGuid==selected || u.BattleUnitGuid==partner) && Located(u) &&
                (old.TileIndex!=u.TileIndex || operation==TacticalRules.Move))
            {
                string origin=Located(old)?$"({old.Column},{old.Row}) -> ":"";
                display+=$" position {origin}({u.Column},{u.Row})";
            }
            if(old.HealthRatio is >=0 and <=1 && u.HealthRatio is >=0 and <=1 && old.HealthRatio!=u.HealthRatio)
                display+=$" HP {Hp(old.HealthRatio.Value)} -> {Hp(u.HealthRatio.Value)}";
            if(display.Length>0)changes.Add($"battleUnitId={u.BattleUnitGuid}"+display);
        }
        string handoff=ActingSideTransition(cmd,a,b,seat);
        if(handoff.Length>0)changes.Insert(0,handoff);
        if(changes.Count==0)return "";
        string more=changes.Count>4?$" and {changes.Count-4} more (check roster)":"";
        return $"\nOwn observations F{before.Meta.SandboxFrame} -> F{after.Meta.SandboxFrame}: "+
            string.Join(" | ",changes.Take(4))+more+". Other actions may have occurred in this interval.";
    }

    // A partner belongs to this observation only if the exact two own deployed members
    // are still visible in the same battle, occupying each other's original cells.
    private static ulong VisibleDeploymentSwapPartner(GameActionCommandDto cmd,EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,BattleCompleteState a,BattleCompleteState b)
    {
        var m=before.Meta;var n=after.Meta;
        static bool Complete(EmpireCompleteHumanView v,BattleCompleteState g)=>
            v.Map?.HexTilesIncluded==true && v.Map.ExploredHexTiles!=null && !v.Map.ExploredHexTiles.Any(h=>h==null) &&
            g.BattleUnits!=null && !g.BattleUnits.Any(u=>u==null) && !g.Report.Units.Any(u=>u==null) &&
            g.ViewerTurn.VisibleFortifications?.Any(w=>w==null)!=true;
        if(!Complete(before,a) || !Complete(after,b) || cmd.ActionType!="battle_tactical" ||
            cmd.Parameters.GetValueOrDefault("operation")!=TacticalRules.Swap ||
            m.EmpireIndex<0 || m.EmpireIndex!=n.EmpireIndex || m.Turn<1 || m.Turn!=n.Turn ||
            !m.IsAlive || !n.IsAlive || m.WorldSeed.HasValue || n.WorldSeed.HasValue ||
            m.EmpireGuid==0 || m.EmpireGuid!=n.EmpireGuid || m.WorldWrap!=n.WorldWrap ||
            m.SeatObservationSequence is not >0 || n.SeatObservationSequence is not >0 ||
            n.SeatObservationSequence<=m.SeatObservationSequence || m.CapturedAtUtc==default || n.CapturedAtUtc<=m.CapturedAtUtc ||
            m.WorldWidth<=0 || m.WorldHeight<=0 || n.WorldWidth!=m.WorldWidth || n.WorldHeight!=m.WorldHeight ||
            a.BattleState!="Deployment" || b.BattleState!=a.BattleState || a.CurrentRound is null or < -1 ||
            a.CurrentRound!=b.CurrentRound || a.ViewerTurn.CurrentTurn!=b.ViewerTurn.CurrentTurn ||
            a.ViewerTurn.OwnGroupRole!=b.ViewerTurn.OwnGroupRole || a.AttackerEmpireIndex!=b.AttackerEmpireIndex ||
            a.DefenderEmpireIndex!=b.DefenderEmpireIndex || a.AttackerEmpireIndex==a.DefenderEmpireIndex ||
            !BattleCellVisibility.Current(a,m.EmpireIndex) || !BattleCellVisibility.Current(b,m.EmpireIndex) ||
            !TacticalRules.IsOurPhase(a,m.EmpireIndex) || !TacticalRules.IsOurPhase(b,m.EmpireIndex) ||
            TacticalGuard.Resolve(before,cmd.Parameters) is not {Phase:"Deployment"} q ||
            q.BattleGuid!=a.BattleGuid || q.From==q.To || !q.Target.StartsWith("own:",StringComparison.Ordinal) ||
            !ulong.TryParse(q.Target.AsSpan(4),NumberStyles.None,CultureInfo.InvariantCulture,out ulong partner) ||
            partner==0 || partner==q.Unit)return 0;
        int seat=m.EmpireIndex;
        bool MarkerOrBattleSight(EmpireCompleteHumanView view,BattleCompleteState battle,ulong who,int tile)
        {
            // The tactical report can show our own unit in a detected world cell.
            // This exception never supplies a missing world marker or foreign unit.
            var matches=battle.BattleUnits.Where(u=>u.OwnBattleUnitGuid==who || u.TileIndex==tile).Take(2).ToArray();
            if(matches is [var active])
                return active.OwnBattleUnitGuid==who && active.EmpireIndex==seat && active.TileIndex==tile &&
                       active.IsVisibleToViewer && !active.IsDead && active.Column==tile%m.WorldWidth && active.Row==tile/m.WorldWidth;
            if(matches.Length!=0 || !battle.ViewerTurn.BattleSightOnly.Contains(tile) ||
               battle.ViewerTurn.VisibleArenaTiles.Contains(tile))return false;
            return view.Map.ExploredHexTiles.Where(h=>h.TileIndex==tile).Take(2).ToArray() is [var hex] &&
                   hex.Column==tile%m.WorldWidth && hex.Row==tile/m.WorldWidth && hex.VisibilityState=="Detected" &&
                   hex.VisibleArmyGuid==0;
        }
        BattleReportUnitDto? At(EmpireCompleteHumanView view,BattleCompleteState battle,ulong who,int tile){
            var t=battle.ViewerTurn;
            if(t.ForceAIControl!=false || t.AutoDeploy!=false || t.DeploymentReady!=false || !t.PlayerControlEnabled ||
                t.ViewerDeploymentTiles?.Count(i=>i==tile)!=1 || tile<0 || tile>=(long)m.WorldWidth*m.WorldHeight ||
                t.VisibleArenaTiles==null || t.BattleSightOnly==null ||
                t.VisibleArenaTiles.Count(i=>i==tile)+t.BattleSightOnly.Count(i=>i==tile)!=1 ||
                t.VisibleArenaTiles.Contains(tile) && view.Map.ExploredHexTiles.Count(h=>h.TileIndex==tile)!=1 ||
                !TacticalRules.LiveCell(view,battle,tile) ||
                !MarkerOrBattleSight(view,battle,who,tile) ||
                TacticalGuard.UnitAt(battle,tile) is not {BattleUnitState:"Deployed",ViewerTurn:not null} unit ||
                unit.EmpireIndex!=seat || unit.BattleUnitGuid!=who || unit.UnitGuid==0 || unit.ArmyGuid==0 ||
                string.IsNullOrWhiteSpace(unit.DefinitionName) || unit.Column!=tile%m.WorldWidth || unit.Row!=tile/m.WorldWidth ||
                battle.Report.Units.Count(u=>u!=null && (u.BattleUnitGuid==who || u.UnitGuid==unit.UnitGuid))!=1)return null;
            return unit;
        }
        static bool Same(BattleReportUnitDto? x,BattleReportUnitDto? y)=>x!=null && y!=null &&
            x.UnitGuid==y.UnitGuid && x.ArmyGuid==y.ArmyGuid && x.DefinitionName==y.DefinitionName;
        return Same(At(before,a,q.Unit,q.From),At(after,b,q.Unit,q.To)) &&
            Same(At(before,a,partner,q.To),At(after,b,partner,q.From)) ? partner : 0;
    }

    private static string ActingSideTransition(GameActionCommandDto cmd,BattleCompleteState prior,BattleCompleteState now,int viewer)
    {
        // The other side can take its actions inside the same numbered round.
        // Only echo the player's own event and the change of control, no foreign identity.
        var p=cmd.Parameters;
        if(cmd.ActionType!="battle_tactical" || p.GetValueOrDefault("operation")!=TacticalRules.EndRound ||
           p.GetValueOrDefault("battleUnitGuid")!="0" || p.GetValueOrDefault("phase")!="ContenderRound" ||
           prior.CurrentRound is not int round || round<0 || p.GetValueOrDefault("round")!=round.ToString(CultureInfo.InvariantCulture) ||
           prior.ViewerTurn.CurrentTurn<0 || p.GetValueOrDefault("battleTurn")!=prior.ViewerTurn.CurrentTurn.ToString(CultureInfo.InvariantCulture) ||
           prior.CurrentRound!=now.CurrentRound || prior.ViewerTurn.CurrentTurn!=now.ViewerTurn.CurrentTurn ||
           prior.BattleState!="ContenderRound" || now.BattleState!=prior.BattleState || now.IsFinished || prior.IsFinished ||
           prior.EmpirePlayingIndex!=viewer || now.EmpirePlayingIndex<0 || now.EmpirePlayingIndex==viewer ||
           prior.ViewerTurn.OwnContenderVerified!=true || now.ViewerTurn.OwnContenderVerified!=true ||
           !prior.ViewerTurn.PlayerControlEnabled || !now.ViewerTurn.PlayerControlEnabled ||
           prior.ViewerTurn.OwnGroupRole is not ("Defender" or "Attacker") ||
           now.ViewerTurn.OwnGroupRole!=prior.ViewerTurn.OwnGroupRole ||
           prior.Report.Available!=true || now.Report.Available!=true ||
           prior.Report.RoundCount!=round || now.Report.RoundCount!=round ||
           prior.Report.SimulationBattleState!=prior.BattleState || now.Report.SimulationBattleState!=now.BattleState ||
           prior.Report.OwnEndRoundCount is not int a || now.Report.OwnEndRoundCount is not int z ||
           a<0 || (long)a+1!=z)return "";
        return $"Own end-round count {a} -> {z}. Another side is acting in round {round}";
    }
}
