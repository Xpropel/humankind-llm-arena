using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Only reached for a rejected continue_routes with a known empty selection.
    // No historic route, map cell or other viewer is consulted.
    private static string? EmptyRouteRefusal(EmpireCompleteHumanView v,Dictionary<string,string> args)
    {
        var m=v.Meta;
        var own=v.Military.OwnArmies;
        var raw=args.GetValueOrDefault("armyIds");
        if(!ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) || !m.IsAlive ||
            m.EmpireIndex<0 || m.EmpireIndex>=m.NumberOfMajorEmpires || m.WorldSeed.HasValue ||
            m.SeatObservationSequence is not >0 || m.CapturedAtUtc==default || v.UnavailableSections?.Count!=0 ||
            m.WorldWidth<=0 || m.WorldHeight<=0 || args.Count!=2 || args.GetValueOrDefault("op")!="continue_routes" ||
            !ulong.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
            raw!=id.ToString(CultureInfo.InvariantCulture) || own.Count!=v.Military.OwnArmyCount ||
            own.Count!=v.Military.OwnArmiesTotalCount || own.Any(x=>x.OwnCondition?.CanFurtherGoToAction!=false) ||
            FieldIdentity.Army(v,id) is not {} a ||
            a.OwnCondition is not {OwnRosterVerified:true,HasGoToAction:false,CanFurtherGoToAction:false} status ||
            a.GoToDestinationTileIndex!=null || a.GoToDestinationTurn!=null ||
            FormationRoster.Select(v,false,id) is not {} roster || roster.Units.Length!=a.UnitsTotalCount ||
            a.Column!=a.TileIndex%m.WorldWidth || a.Row!=a.TileIndex/m.WorldWidth)
            return null;

        bool Member(UnitCompleteState u)=>u?.UnitGuid is ulong unit && roster.Units.Contains(unit);
        if(own.Any(x=>x!=a && x.Units?.Any(Member)!=false) ||
            v.Military.OwnSquadrons?.Any(x=>x==null || x.SquadronGuid==id || x.Units?.Any(Member)!=false)!=false)
            return null;

        string prefix=FormattableString.Invariant($"ERROR [RouteSelection] No order sent. At T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame} army {id} has no GoTo route to resume. Cause unknown.");
        if(a.IsLocked==false && status.IsLockedByBattle==false && a.ViewerBattleSlot==null &&
            v.Military.ActiveBattles is {Count:0})
            return prefix+" Refresh view_panel(tab=\"military\") before retrying.";

        // A lock does not explain how the route ended. Only link this viewer's
        // own main army in a uniquely identified, unfinished confirmation.
        if(a.IsLocked!=true || status.IsLockedByBattle!=true || a.ViewerBattleSlot!=0 ||
            v.Military.ActiveBattles is not [BattleCompleteState b] || b.ViewerBattleSlot!=0 ||
            b.BattleGuid==0 || b.IsFinished || b.BattleState!="Confirmation" ||
            b.ViewerTurn is not {BattleState:"Confirmation",OwnContenderVerified:true} t ||
            t.EmpireIndex!=m.EmpireIndex || t.ViewerRole!=t.OwnGroupRole)
            return null;
        bool main=t.OwnGroupRole switch
        {
            "Attacker"=>b.AttackerEmpireIndex==m.EmpireIndex && b.AttackerMainArmyGuid==id &&
                b.DefenderEmpireIndex!=m.EmpireIndex && b.DefenderMainArmyGuid!=id,
            "Defender"=>b.DefenderEmpireIndex==m.EmpireIndex && b.DefenderMainArmyGuid==id &&
                b.AttackerEmpireIndex!=m.EmpireIndex && b.AttackerMainArmyGuid!=id,
            _=>false
        };
        if(!main)return null;
        string panel=InspectionAndMetaToolHandler.CurrentEngagement(v,a);
        return panel.Length>0 ? prefix+" Battle lock reported."+panel : null;
    }
}
