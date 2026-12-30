using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

internal static class RouteContinuation
{
    // A visible but empty marker can lag the verified own roster.
    // Keep the roster position separate from clearance of the GoTo.
    private static bool ContinuationCell(EmpireCompleteHumanView view,ArmyCompleteState army,ulong[] roster,bool initial)
    {
        if(!view.Meta.IsAlive || view.Meta.WorldSeed.HasValue || !RouteDisclosure.CurrentCell(view,army.TileIndex) ||
            view.Military.OwnArmies.Any(other=>other!=army && (other.TileIndex==army.TileIndex || other.Units==null ||
                other.Units.Any(u=>u?.UnitGuid is ulong id && roster.Contains(id)))))return false;
        var cell=FieldIdentity.Visible(view,army.TileIndex);
        return cell?.VisibleArmyGuid==(initial?army.ArmyGuid:0UL) &&
            view.Map.ExploredHexTiles.Count(c=>c.VisibilityState=="LiveVisible" && c.VisibleArmyGuid==army.ArmyGuid)==(initial?1:0);
    }

    // Own route orders may span the map seam. Read both positions directly.
    // A formation can be Idle between steps while its GoTo remains active.
    internal static string Notice(EmpireCompleteHumanView before,EmpireCompleteHumanView after,ArmyCompleteState[] selected)
    {
        if(before?.Meta is not {SeatObservationSequence:>0} || after?.Meta is not {SeatObservationSequence:>0} ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) || before.Meta.SandboxFrame<0 ||
            before.UnavailableSections?.Count!=0 || after.UnavailableSections?.Count!=0 ||
            string.IsNullOrWhiteSpace(before.Meta.GameId) || string.IsNullOrWhiteSpace(before.Meta.LoadId) ||
            !PlayerViewBoundary.SameFrameScope(before,after) || after.Meta.SandboxFrame<=before.Meta.SandboxFrame ||
            after.Meta.SeatObservationSequence<=before.Meta.SeatObservationSequence ||
            before.Meta.WorldWidth!=after.Meta.WorldWidth || before.Meta.WorldHeight!=after.Meta.WorldHeight ||
            ArmyReadinessOptions.Continuing(before) is not {Length:>0} original || selected.Length!=original.Length ||
            !selected.SequenceEqual(original) || after.Military?.OwnArmies is not {} now ||
            now.Any(x=>x==null || x.OwnerEmpireIndex!=after.Meta.EmpireIndex || x.ArmyGuid==0) ||
            now.Select(x=>x.ArmyGuid).Distinct().Count()!=now.Count)return "";
        int width=after.Meta.WorldWidth,height=after.Meta.WorldHeight;
        bool Tile(int x)=>x>=0 && x<(long)width*height && width>0 && height>0;
        bool Own(ArmyCompleteState x)=>Tile(x.TileIndex) && x.Column==x.TileIndex%width && x.Row==x.TileIndex/width;
        var details=new List<string>();
        int stops=0,index=-1;bool moving=false;
        ulong inspect=0;
        foreach(var a in selected){
            if(!Own(a) || a.OwnCondition?.OwnRosterVerified!=true || a.Units==null || a.Units.Count!=a.UnitsTotalCount ||
                a.Units.Count==0 || a.GoToDestinationTileIndex is not int target || !Tile(target) || target==a.TileIndex ||
                now.SingleOrDefault(y=>y.ArmyGuid==a.ArmyGuid) is not {} b || !Own(b) ||
                b.OwnCondition?.OwnRosterVerified!=true || b.Units==null || b.Units.Count!=b.UnitsTotalCount ||
                b.OwnCondition.CanFurtherGoToAction!=false || b.OwnCondition.HasGoToAction is not bool active ||
                FormationRoster.Select(before,false,a.ArmyGuid) is not {} x ||
                FormationRoster.Select(after,false,a.ArmyGuid) is not {} y || !x.Units.Order().SequenceEqual(y.Units.Order()))continue;
            string status;
            if(active){
                if(b.GoToDestinationTileIndex!=target || b.TileIndex==a.TileIndex)continue;
                if(b.TileIndex==target){
                    if(before.Meta.CapturedAtUtc==default || before.Meta.CapturedAtUtc>=after.Meta.CapturedAtUtc ||
                        !ContinuationCell(before,a,x.Units,true))continue;
                    bool gap=ContinuationCell(after,b,y.Units,false);
                    // Preserve the original single-army gap message. For a new
                    // detail require a unique map reading for this actor, not
                    // a second army's position at a shared destination.
                    bool Clear(EmpireCompleteHumanView v,ArmyCompleteState z) =>
                        z is {State:"Idle",IsLocked:false,IsRetreating:false,IsAutoExplore:false,
                            OwnCondition.IsLockedByBattle:false,NativeBattleIndex:null,ViewerBattleSlot:null} &&
                        v.Military.VisibleForeignArmies?.All(f=>f!=null && f.TileIndex!=z.TileIndex && f.ArmyGuid!=z.ArmyGuid)==true;
                    if((!gap || selected.Length!=1) &&
                        (selected.Length>6 || before.Meta.EmpireGuid==0 || before.Meta.EmpireGuid!=after.Meta.EmpireGuid ||
                         before.Meta.BridgeVersion!=after.Meta.BridgeVersion || !Clear(before,a) || !Clear(after,b) ||
                         !gap && !ContinuationCell(after,b,y.Units,true)))continue;
                    status=gap
                        ? "Own roster at the listed tile. No matching map flag. GoTo remains active. No further step available now. "+
                          $"Recheck view_panel(tab=\"military\") and map_hex(x={b.Column},y={b.Row}) before reissuing. No follow-up action confirmed."
                        : "Own roster and map flag at the listed tile. GoTo remains active. No further step available now. "+
                          "Route completion unconfirmed. Recheck view_panel(tab=\"military\") before reissuing.";
                }else{
                    status="Route still active, destination not reached.";
                    moving=true;
                }
            }else{
                if(b.GoToDestinationTileIndex!=null)continue;
                if(b.TileIndex!=target){
                    stops++;
                    bool Free(ArmyCompleteState army)=>army.IsLocked==false && !army.IsRetreating &&
                        army.IsAutoExplore==false && army.OwnCondition?.IsLockedByBattle==false;
                    if(selected.Length is >=2 and <=6 && b.TileIndex!=a.TileIndex && b.GoToDestinationTurn==null &&
                        before.Meta.Turn>0 && before.Meta.EmpireGuid!=0 && before.Meta.EmpireGuid==after.Meta.EmpireGuid &&
                        before.Meta.BridgeVersion==after.Meta.BridgeVersion && before.Meta.CapturedAtUtc!=default &&
                        before.Meta.CapturedAtUtc<after.Meta.CapturedAtUtc && Free(a) && Free(b) &&
                        ContinuationCell(before,a,x.Units,true) && ContinuationCell(after,b,y.Units,true)){
                        index=details.Count;
                        inspect=b.ArmyGuid;
                    }
                }
                status=b.TileIndex==target?"At destination, route ended.":"Route ended away from its destination.";
            }
            bool spent=b.Units is {Count:>0} units &&
                units.All(u=>u is {MovementRatioExact:0,MovementRatio:0});
            string mp=spent?" All units have 0 movement left.":"";
            details.Add($"armyId={b.ArmyGuid} ({a.Column},{a.Row}) -> ({b.Column},{b.Row}), "+
                $"destination ({target%width},{target/width}). {status}{mp}");
            if(details.Count==6)break;
        }
        if(details.Count==0)return "";
        // Per-army advice only. A different route in this group remains active.
        // Do not infer a cancellation, a hostile obstruction, or a safe replacement.
        if(moving && stops==1 && index>=0 && details.Count==selected.Length)
            details[index]+=$" continue_routes cannot resume this army. Recheck view_panel(tab=\"military\",targetId=\"actions:army:{inspect}\").";
        string more=details.Count<selected.Length?" Check the military panel for the other armies.":"";
        return $"\nOwn routes F{before.Meta.SandboxFrame} -> F{after.Meta.SandboxFrame} | "+string.Join(" | ",details)+more+
            SimulationOrderToolHandler.ContinuingScience(before,after);
    }
}
