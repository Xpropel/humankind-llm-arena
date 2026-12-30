using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // A selected own destination does not reveal any current target-tile facts.
    // Continue routes is a separate command. Do not infer movement cost or a cause.
    internal static string PositiveRouteCheck(EmpireCompleteHumanView view,ArmyCompleteState army,float? remaining)
    {
        if(remaining is not (>0 and <=1) || army?.MovementSpeed is not (>0 and <float.MaxValue) ||
            view?.Meta is not {IsAlive:true,WorldSeed:null,Turn:>0,EmpireIndex:>=0,WorldWidth:>0,WorldHeight:>0,
                SandboxFrame:>=0,SeatObservationSequence:>0} m || view.UnavailableSections?.Count!=0 ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) || FieldIdentity.Army(view,army.ArmyGuid)!=army ||
            army.IsLocked!=false || army.IsAutoExplore!=false ||
            army.OwnCondition is not {OwnRosterVerified:true,IsLockedByBattle:false,HasGoToAction:true,CanFurtherGoToAction:false} ||
            army.Column<0 || army.Column>=m.WorldWidth || army.Row<0 || army.Row>=m.WorldHeight ||
            army.TileIndex!=(long)army.Row*m.WorldWidth+army.Column ||
            army.GoToDestinationTileIndex is not int tile || tile<0 || tile>=(long)m.WorldWidth*m.WorldHeight || tile==army.TileIndex ||
            army.Units is not {Count:>0} units || units.Count!=army.UnitsTotalCount)return "";
        var ids=new HashSet<ulong>();
        decimal min=1;
        foreach(var u in units){
            if(u?.UnitGuid is not ulong id || id==0 || !ids.Add(id) ||
                u.MovementRatioExact is not (>0 and <=1) || (float)u.MovementRatioExact.Value!=u.MovementRatio)return "";
            min=Math.Min(min,u.MovementRatioExact.Value);
        }
        return (float)min==remaining
            ?" [En route. This army cannot use continue_routes now. Check position next turn.]":"";
    }

    // This is a current player reading. It neither binds a previous move nor proves that a route ended.
    internal static string AtActiveGoal(EmpireCompleteHumanView view,ArmyCompleteState army)
    {
        if(army is not {State:"Idle",IsLocked:false,IsRetreating:false,IsAutoExplore:false,NativeBattleIndex:null,ViewerBattleSlot:null,
            GoToDestinationTileIndex:int goal,GoToDestinationTurn:>=0 and <int.MaxValue,
            OwnCondition:{HasGoToAction:true,CanFurtherGoToAction:false,OwnRosterVerified:true,IsLockedByBattle:false}} ||
            goal!=army.TileIndex ||
            view?.Meta is not {IsAlive:true,WorldSeed:null,EmpireGuid:>0,EmpireIndex:>=0,Turn:>0,
                SandboxFrame:>=0,SeatObservationSequence:>0,WorldWidth:>0,WorldHeight:>0} m ||
            m.EmpireIndex>=m.NumberOfMajorEmpires || m.CapturedAtUtc==default || view.UnavailableSections is not {Count:0} ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ||
            view.Military is not {OwnArmies:{} own,OwnSquadrons:{} air,VisibleForeignArmies:{} foreign} ||
            own.Count!=view.Military.OwnArmiesTotalCount || own.Count!=view.Military.OwnArmyCount ||
            ArmyReadinessOptions.Continuing(view)==null || FieldIdentity.Army(view,army.ArmyGuid)!=army ||
            FormationRoster.Select(view,false,army.ArmyGuid) is not {} roster || roster.Units.Length!=army.UnitsTotalCount ||
            army.Units.Any(u=>u.MovementRatioExact is not (>=0 and <=1) || (float)u.MovementRatioExact.Value!=u.MovementRatio) ||
            !RouteDisclosure.CurrentCell(view,goal) || FieldIdentity.Visible(view,goal) is not {} tile ||
            tile.VisibleArmyGuid!=army.ArmyGuid || tile.Column!=army.Column || tile.Row!=army.Row ||
            view.Map.ExploredHexTiles.Count(h=>h.Column==army.Column && h.Row==army.Row)!=1 ||
            view.Map.ExploredHexTiles.Count(h=>h.VisibleArmyGuid==army.ArmyGuid)!=1 ||
            foreign.Any(f=>f==null || f.TileIndex==goal || f.ArmyGuid==army.ArmyGuid))return "";
        bool Conflict(UnitCompleteState u)=>u?.UnitGuid is not ulong id || id==0 || roster.Units.Contains(id);
        if(own.Any(a=>a!=army && (a.TileIndex==goal || a.Units==null || a.Units.Count!=a.UnitsTotalCount || a.Units.Any(Conflict))) ||
            air.Any(s=>s?.Units==null || s.Units.Count!=s.UnitCount || s.Units.Any(Conflict)))return "";
        return " [On listed tile. GoTo active. This army cannot use continue_routes now. Route completion unconfirmed. Check military without resending.]";
    }

    // Add only to intact rows after ordinary roster selection and section capping.
    // An optional cue never takes the space of another army or a diplomacy notice.
    internal static string AddRouteChecks(string text,int limit,List<(string Row,string Cue)> notes)
    {
        foreach(var (row,cue) in notes){
            if(cue.Length==0 || cue.Length>limit-text.Length || row.Length==0 || row.Contains('\n') || row.Contains('\r'))continue;
            int at=text.IndexOf(row,StringComparison.Ordinal);
            if(at<0 || at>0 && text[at-1]!='\n' || text.LastIndexOf(row,StringComparison.Ordinal)!=at)continue;
            int end=at+row.Length;
            if(end<text.Length && text[end] is not ('\r' or '\n') &&
                !text.AsSpan(end).StartsWith(" | Units=",StringComparison.Ordinal))continue;
            text=text.Insert(end,cue);
        }
        return text;
    }
}
