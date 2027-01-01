using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// The placement price does not describe movement. Keep the direct rule in the
// quote and the actual before/after values in the receipt as separate facts.
internal static class FoundingMovement
{
    internal const string Rule =
        "Successful direct camp or city founding sets all remaining units in that army to 0 MP, even at UnitCost=0.";
    private sealed record Reading(string Amount,bool Empty,int Count,ulong[] Units);

    private static Reading? Read(EmpireCompleteHumanView view,ulong id,int tile)
    {
        var m=view.Meta;
        if(m==null || m.EmpireIndex<0 || m.Turn<1 || m.SandboxFrame<0 ||
            string.IsNullOrEmpty(m.GameId) || string.IsNullOrEmpty(m.LoadId) || view.UnavailableSections is not {Count:0} ||
            m.WorldWidth<1 || m.WorldHeight<1 || tile<0 || tile>=(long)m.WorldWidth*m.WorldHeight ||
            FieldIdentity.Army(view,id) is not {} army || army.TileIndex!=tile ||
            army.Column!=tile%m.WorldWidth || army.Row!=tile/m.WorldWidth ||
            army.OwnCondition?.OwnRosterVerified!=true || army.Units is not {Count:>0} units ||
            army.UnitsTotalCount!=units.Count || CityReadings.Value(null,army.MovementSpeed) is not decimal speed ||
            speed<=0 || speed>int.MaxValue)return null;
        var members=new HashSet<ulong>();decimal minimum=1;bool empty=true;
        foreach(var u in units){
            if(u?.UnitGuid is not ulong member || member==0 || !members.Add(member) ||
                u.MovementRatioExact is not decimal ratio || ratio is <0 or >1 ||
                u.MovementRatio is not float approximate || !float.IsFinite(approximate) ||
                (float)ratio!=approximate)return null;
            minimum=Math.Min(minimum,ratio);
            empty&=ratio==0;
        }
        if(view.Military.OwnArmies.Any(a=>a==null || a.ArmyGuid!=id &&
            (a.Units==null || a.Units.Any(u=>u?.UnitGuid is ulong other && members.Contains(other)))))return null;
        string Num(decimal n)=>n.ToString("0.############################",CultureInfo.InvariantCulture);
        return new(Num(speed*minimum)+"/"+Num(speed),empty,units.Count,members.Order().ToArray());
    }

    internal static bool ExhaustedOnBothReads(EmpireCompleteHumanView before, EmpireCompleteHumanView after,
        ulong army, int tile) =>
        Read(before, army, tile) is { Empty: true } first &&
        Read(after, army, tile) is { Empty: true } last && first.Units.SequenceEqual(last.Units);

    // A pair of own observations is not a sampled path. Never reconstruct intermediate cells.
    internal static string MoveOrderLine(EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong id,int target)
        => ReadMovePair(before,after,id,target,false);

    // Only WithMovePair after a bound AutoExplore transition. Never used to carry a route into history.
    internal static string ManualTransitLine(EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong id,int target)
        => ReadMovePair(before,after,id,target,true);

    private static string ReadMovePair(EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong id,int target,bool fromExplore)
    {
        if(before?.Meta is not {} a || after?.Meta is not {} b || !PlayerViewBoundary.SameFrameScope(before,after) ||
            a.WorldSeed.HasValue || b.WorldSeed.HasValue || !a.IsAlive || !b.IsAlive || a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) || a.BridgeVersion!=b.BridgeVersion ||
            a.SeatObservationSequence is not >0 || b.SeatObservationSequence is not >0 ||
            b.SeatObservationSequence<=a.SeatObservationSequence || a.CapturedAtUtc==default ||
            b.CapturedAtUtc<=a.CapturedAtUtc || b.SandboxFrame<=a.SandboxFrame ||
            a.WorldWidth<=0 || a.WorldHeight<=0 || target<0 || target>=(long)a.WorldWidth*a.WorldHeight ||
            FieldIdentity.Army(before,id) is not {} first || FieldIdentity.Army(after,id) is not {} last ||
            first.TileIndex==target || first.IsAutoExplore!=fromExplore || last.IsAutoExplore!=false ||
            first.OwnCondition is not {HasGoToAction:bool prior,IsLockedByBattle:false} ||
            last.OwnCondition is not {HasGoToAction:bool active,IsLockedByBattle:false,CanFurtherGoToAction:bool next} ||
            prior!=first.GoToDestinationTileIndex.HasValue ||
            !RouteDisclosure.CurrentCell(before,first.TileIndex) || !RouteDisclosure.CurrentCell(after,last.TileIndex) ||
            Read(before,id,first.TileIndex) is not {} x || Read(after,id,last.TileIndex) is not {} y ||
            !x.Units.SequenceEqual(y.Units))return "";
        if(fromExplore && (prior || first.GoToDestinationTurn!=null || first.OwnCondition.CanFurtherGoToAction!=false ||
            !active || next || first.TileIndex==last.TileIndex || last.GoToDestinationTurn is not (>=0 and <int.MaxValue)))return "";
        int width=a.WorldWidth;int? old=first.GoToDestinationTileIndex;
        if(old is int cell && (cell<0 || cell>=(long)width*a.WorldHeight || cell==first.TileIndex))return "";
        // Only in-transit moves and arrivals replacing a different observed target.
        bool changed=prior && old!=target;
        if(active ? last.TileIndex==target || last.GoToDestinationTileIndex!=target ||
            first.TileIndex==last.TileIndex && old==target :
            !changed || last.TileIndex!=target || next || last.GoToDestinationTileIndex.HasValue ||
            last.GoToDestinationTurn.HasValue)return "";
        string Cell(int i)=>FormattableString.Invariant($"({i%width},{i/width})");
        string priorNote=old is int previous?
            RouteDisclosure.CurrentCell(before,previous) && RouteDisclosure.CurrentCell(after,previous)?
                "prior target "+Cell(previous):"prior target withheld":"no prior target";
        string status=active?"active. Arrival unconfirmed. Continue action "+(next?"available now.":"unavailable now."):
            "reached. No active route.";
        return FormattableString.Invariant($"Own order {id} | F{a.SandboxFrame} {Cell(first.TileIndex)} MP {x.Amount}, {priorNote} | F{b.SandboxFrame} {Cell(last.TileIndex)} MP {y.Amount} | selected {Cell(target)} {status}");
    }

    // Called only for a ticket-bound, displaced army short of its target.
    // MP in these observations cannot explain why the route ended.
    internal static string Stopped(EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong army,int target)
    {
        if(before.Meta is not {} a || after.Meta is not {} b || a.WorldSeed.HasValue || b.WorldSeed.HasValue ||
            !PlayerViewBoundary.SameFrameScope(before,after) || a.BridgeVersion!=b.BridgeVersion ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
            a.SandboxFrame>=b.SandboxFrame || a.WorldWidth<=0 || a.WorldHeight<=0 ||
            a.SeatObservationSequence is not >0 || b.SeatObservationSequence is not >0 ||
            a.SeatObservationSequence>=b.SeatObservationSequence ||
            a.CapturedAtUtc==default || a.CapturedAtUtc>=b.CapturedAtUtc ||
            a.WorldWidth!=b.WorldWidth || a.WorldHeight!=b.WorldHeight ||
            target<0 || target>=(long)a.WorldWidth*a.WorldHeight ||
            FieldIdentity.Army(before,army) is not {} first || FieldIdentity.Army(after,army) is not {} last ||
            first.TileIndex==target || last.TileIndex==target || last.TileIndex==first.TileIndex ||
            first.OwnCondition is not {IsLockedByBattle:false,HasGoToAction:bool started} ||
            (started?first.GoToDestinationTileIndex!=target:first.GoToDestinationTileIndex!=null) ||
            last.OwnCondition is not {IsLockedByBattle:false,HasGoToAction:false,CanFurtherGoToAction:false} ||
            last.GoToDestinationTileIndex!=null || last.GoToDestinationTurn!=null ||
            first.IsAutoExplore!=false || last.IsAutoExplore!=false || first.IsLocked!=false || last.IsLocked!=false ||
            !RouteDisclosure.CurrentCell(before,first.TileIndex) || !RouteDisclosure.CurrentCell(after,last.TileIndex) ||
            Read(before,army,first.TileIndex) is not {} old || Read(after,army,last.TileIndex) is not {} current ||
            !old.Units.SequenceEqual(current.Units))return "";
        return $" Observed MP F{a.SandboxFrame} {old.Amount} -> F{b.SandboxFrame} {current.Amount}. No active GoTo route."+Exploration(before,after);
    }

    // Never attribute all exploration between samples to this one order.
    private static string Exploration(EmpireCompleteHumanView a,EmpireCompleteHumanView b)
    {
        static HashSet<int>? Cells(EmpireCompleteHumanView v){
            if(v.Map is not {HexTilesIncluded:true,ExploredHexTiles:{Count:>0} cells} map ||
                cells.Count!=map.ExploredTileCount || v.Meta.WorldWidth<=0 || v.Meta.WorldHeight<=0)return null;
            var seen=new HashSet<int>();
            foreach(var h in cells){
                if(h==null || h.VisibilityState is not ("LiveVisible" or "ExploredFogged" or "Detected") ||
                    h.Column<0 || h.Column>=v.Meta.WorldWidth || h.Row<0 || h.Row>=v.Meta.WorldHeight ||
                    h.TileIndex!=(long)h.Row*v.Meta.WorldWidth+h.Column || !seen.Add(h.TileIndex))return null;
            }
            return seen;
        }
        if(Cells(a) is not {} left || Cells(b) is not {} right || !left.IsSubsetOf(right))return "";
        return $" Map change across these observations (all sources) | NewlyRevealedHexes=`+{right.Count-left.Count}`.";
    }

    // This only describes an outstanding route. Position and movement
    // come from two scoped player views, never from pathfinding or predictions.
    internal static string Travelling(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        ulong army,int target,bool camp=false)
    {
        if(before?.Meta is not {} a || after?.Meta is not {} b ||
            !PlayerViewBoundary.SameFrameScope(before,after) || a.BridgeVersion!=b.BridgeVersion ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
            a.SandboxFrame>=b.SandboxFrame || a.WorldWidth<1 || a.WorldHeight<1 ||
            a.SeatObservationSequence is not >0 || b.SeatObservationSequence is not >0 ||
            a.SeatObservationSequence>=b.SeatObservationSequence ||
            a.CapturedAtUtc==default || a.CapturedAtUtc>=b.CapturedAtUtc ||
            a.WorldWidth!=b.WorldWidth || a.WorldHeight!=b.WorldHeight ||
            target<0 || target>=(long)a.WorldWidth*a.WorldHeight ||
            before.Settlements==null || after.Settlements==null ||
            before.Settlements.Any(s=>s==null || s.TileIndex==target) ||
            after.Settlements.Any(s=>s==null || s.TileIndex==target) ||
            FieldIdentity.Army(before,army) is not {} first || FieldIdentity.Army(after,army) is not {} last ||
            first.GoToDestinationTileIndex==target || last.TileIndex==target ||
            first.OwnCondition?.IsLockedByBattle!=false || last.OwnCondition?.IsLockedByBattle!=false ||
            first.IsAutoExplore==true || last.IsAutoExplore==true ||
            last.OwnCondition.HasGoToAction!=true || last.GoToDestinationTileIndex!=target ||
            !RouteDisclosure.CurrentCell(before,first.TileIndex) || !RouteDisclosure.CurrentCell(after,last.TileIndex) ||
            Read(before,army,first.TileIndex) is not {} old || Read(after,army,last.TileIndex) is not {} current ||
            !old.Units.SequenceEqual(current.Units))return "";
        string status=last.OwnCondition.CanFurtherGoToAction switch{
            true=>"Route continuation currently available.",false=>"Route continuation currently unavailable.",
            _=>"Route continuation unknown."};
        bool replaced=first.OwnCondition.HasGoToAction==true && first.GoToDestinationTileIndex is int prior &&
            prior>=0 && prior<(long)a.WorldWidth*a.WorldHeight && prior!=target;
        // The view identifies a selected destination, not a new outpost. Keep
        // order eligibility, movement and construction separate.
        string advice="";
        if(camp && a.IsAlive && b.IsAlive && a.WorldSeed==null && b.WorldSeed==null &&
           first.IsAutoExplore==false && last.IsAutoExplore==false && first.IsLocked==false && last.IsLocked==false &&
           !first.IsRetreating && !last.IsRetreating && last.OwnCondition.CanFurtherGoToAction.HasValue &&
           (replaced || first.OwnCondition.HasGoToAction==false && first.GoToDestinationTileIndex==null) &&
           FieldIdentity.Visible(before,first.TileIndex)?.VisibleArmyGuid==army &&
           FieldIdentity.Visible(after,last.TileIndex)?.VisibleArmyGuid==army &&
           RouteDisclosure.CurrentCell(before,target) && RouteDisclosure.CurrentCell(after,target) &&
           MapIdentity.OwnCity(after,"outposts",out var ambiguous)==null && !ambiguous)
            advice=FormattableString.Invariant($" No own site observed there at F{b.SandboxFrame}. Do not repeat found_outpost while this route is active. Check position in view_panel(tab=\"military\",targetId=\"{army}\"). Look for ({target%a.WorldWidth},{target/a.WorldWidth}) in view_panel(tab=\"cities\",targetId=\"outposts\"). BeingSettled means construction is in progress. Camp marks a completed outpost.");
        string selected=replaced?" New target":" Target";
        return $" Observed F{a.SandboxFrame} ({first.Column},{first.Row}) MP {old.Amount} -> "+
            $"F{b.SandboxFrame} ({last.Column},{last.Row}) MP {current.Amount}."+
            selected+$" ({target%a.WorldWidth},{target/a.WorldWidth}) remains active. {status}"+advice;
    }

    internal static string PlacementNote(EmpireCompleteHumanView view,ulong id,int tile)
    {
        string current=Read(view,id,tile) is {} info
            ?$" Input F{view.Meta.SandboxFrame} army {id} MP={info.Amount}.":"";
        return Rule+current;
    }

    private static string PriorRoute(EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong id,int tile)
    {
        var m=before.Meta;var n=after.Meta;
        if(m.BridgeVersion!="0.6.20" || n.BridgeVersion!=m.BridgeVersion || !m.IsAlive || !n.IsAlive ||
            m.WorldSeed.HasValue || n.WorldSeed.HasValue || m.SeatObservationSequence is not >0 ||
            n.SeatObservationSequence is not >0 || m.SeatObservationSequence>=n.SeatObservationSequence ||
            m.CapturedAtUtc==default || m.CapturedAtUtc>=n.CapturedAtUtc ||
            FieldIdentity.Army(before,id) is not {} first || FieldIdentity.Army(after,id) is not {} final ||
            first.OwnCondition is not {HasGoToAction:true,IsLockedByBattle:false} ||
            final.OwnCondition is not {HasGoToAction:false,CanFurtherGoToAction:false,IsLockedByBattle:false} ||
            first.IsAutoExplore!=false || final.IsAutoExplore!=false || first.GoToDestinationTileIndex is not int prior ||
            prior<0 || prior>=(long)m.WorldWidth*m.WorldHeight || prior==tile || final.GoToDestinationTileIndex.HasValue ||
            final.GoToDestinationTurn.HasValue || before.Settlements==null || before.Settlements.Any(c=>c==null || c.TileIndex==tile) ||
            after.Settlements?.Where(c=>c?.TileIndex==tile).Take(2).ToArray() is not [{SettlementGuid:>0} site] ||
            site.Status is not ("Camp" or "BeingSettled" or "City") || site.Column!=first.Column || site.Row!=first.Row ||
            before.Settlements.Any(c=>c.SettlementGuid==site.SettlementGuid) ||
            after.Settlements.Count(c=>c?.SettlementGuid==site.SettlementGuid)!=1)return "";
        bool InSight(EmpireCompleteHumanView v)=>v.Map?.ExploredHexTiles is {} rows &&
            rows.All(c=>c!=null) && rows.Count(c=>c.TileIndex==tile)==1 && rows.Count(c=>c.TileIndex==prior)==1 &&
            FieldIdentity.Visible(v,tile)?.VisibleArmyGuid==id && FieldIdentity.Visible(v,prior)!=null;
        if(!InSight(before) || !InSight(after))return "";
        return $" Previous destination ({prior%m.WorldWidth},{prior/m.WorldWidth}) active at F{m.SandboxFrame}."+
            $" No active route at F{n.SandboxFrame}. Army {id} remains at ({final.Column},{final.Row}).";
    }

    internal static string Observation(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        string action,string order,ulong army,int tile)
    {
        if(action!="found_outpost" || order is not ("OrderArmySettle" or "OrderArmyConvertToCity") ||
            before.Meta is not {} b || after.Meta is not {} f || b.GameId!=f.GameId || b.LoadId!=f.LoadId ||
            b.Turn!=f.Turn || b.EmpireIndex!=f.EmpireIndex || b.SandboxFrame>=f.SandboxFrame ||
            b.WorldWidth!=f.WorldWidth || b.WorldHeight!=f.WorldHeight ||
            Read(before,army,tile) is not {} old || Read(after,army,tile) is not {} now ||
            !old.Units.SequenceEqual(now.Units))return "";
        var text=$" Observed army {army} MP {old.Amount} -> {now.Amount} (F{b.SandboxFrame} to F{f.SandboxFrame}).";
        return text+(now.Empty?$" All remaining units have 0 MP ({now.Count}/{now.Count}).":"")+
            PriorRoute(before,after,army,tile);
    }
}
