using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    private static string MissingPinArmy(EmpireCompleteHumanView view,ulong armyId,string cat,
        string tcFilter,int? territoryId,int? limit)
    {
        string? gap = OwnMarkerGap(view,armyId,null);
        // Omitting the army starts a separate list. Water filters can change with the reference army.
        if (gap != null && cat == "frontiers" && tcFilter == "land")
        {
            string area = territoryId is int region ? FormattableString.Invariant($", territoryId={region}") : "";
            string rows = limit is int count ? FormattableString.Invariant($", limit={count}") : "";
            gap += " For general land frontiers without armyId, start a new list with " +
                $"map_pins(type=\"frontiers\", terrainClass=\"land\"{area}{rows}). Distances are geometric. Reachability is unverified.";
        }
        return "ERROR: "+(gap ?? "Use a single armyId from your current roster.");
    }

    // Call only for an arrival already established by the order handler. A map
    // discrepancy does not establish occupancy, combat or permission to target.
    public static string? ArrivalMarkerGap(EmpireCompleteHumanView v,ulong id,int target)
    {
        if(FieldIdentity.Army(v,id) is not {OwnCondition:{OwnRosterVerified:true,IsLockedByBattle:false,
            HasGoToAction:false,CanFurtherGoToAction:false},GoToDestinationTileIndex:null,GoToDestinationTurn:null,
            IsAutoExplore:false,IsRetreating:false,Units:{Count:>0}} own || own.TileIndex!=target ||
            own.State=="Ransacking" || v.Military.VisibleForeignArmies==null || v.Military.OwnSquadrons==null ||
            v.Military.VisibleForeignArmies.Any(x=>x==null) || !RouteDisclosure.CurrentCell(v,target) ||
            FieldIdentity.Visible(v,target)?.VisibleArmyGuid!=0 ||
            v.Map.ExploredHexTiles.Any(h=>h.VisibilityState=="LiveVisible" && h.VisibleArmyGuid==id))return null;
        bool Reused(UnitCompleteState u)=>u?.UnitGuid is not >0 || own.Units.Any(k=>k?.UnitGuid==u.UnitGuid);
        if(v.Military.OwnArmies.Any(a=>a==null || a!=own && (a.Units==null || a.Units.Any(Reused))) ||
            v.Military.OwnSquadrons.Any(s=>s?.Units==null || s.Units.Any(Reused)))return null;
        return OwnMarkerGap(v,id,null);
    }

    // A route only needs the roster position and the missing map confirmation.
    // Use map_hex's existing complete, live, unique observation gate.
    public static string? OwnRouteMarkerGap(EmpireCompleteHumanView v,int tile) =>
        OwnMarkerGap(v,null,tile,route:true);

    // A newly arrived own formation can be present on the roster before the
    // visible map has its marker. Do not create a matching pin or unit record.
    private static string? OwnMarkerGap(EmpireCompleteHumanView v,ulong? armyId,int? selectedTile,bool route=false)
    {
        if(v?.Meta is not {IsAlive:true,WorldSeed:null,WorldWidth:>0,WorldHeight:>0,SeatObservationSequence:>0,
            SandboxFrame:>=0,Turn:>0,EmpireIndex:>=0,BridgeVersion:"0.6.20"} m || m.CapturedAtUtc==default ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections is not {Count:0} || armyId.HasValue==selectedTile.HasValue ||
            v.Military?.OwnArmies==null || v.Military.VisibleForeignArmies==null ||
            v.Military.OwnArmies.Where(x=>x!=null && (armyId.HasValue?x.ArmyGuid==armyId.Value:x.TileIndex==selectedTile))
                .Take(2).ToArray() is not [var own] || own.ArmyGuid==0 ||
            own.OwnerEmpireIndex!=m.EmpireIndex || own.TileIndex<0 || own.TileIndex>=(long)m.WorldWidth*m.WorldHeight ||
            own.Column!=own.TileIndex%m.WorldWidth || own.Row!=own.TileIndex/m.WorldWidth ||
            own.Units is not {Count:>0} || own.UnitsTotalCount!=own.Units.Count ||
            own.Units.Any(u=>u?.UnitGuid is not >0) || own.Units.Select(u=>u.UnitGuid).Distinct().Count()!=own.Units.Count ||
            v.Military.OwnArmies.Count(x=>x?.TileIndex==own.TileIndex || x?.ArmyGuid==own.ArmyGuid)!=1 ||
            v.Military.VisibleForeignArmies.Any(x=>x?.ArmyGuid==own.ArmyGuid || x?.TileIndex==own.TileIndex) ||
            !RouteDisclosure.CurrentCell(v,own.TileIndex) ||
            FieldIdentity.Visible(v,own.TileIndex)?.VisibleArmyGuid!=0)return null;
        if(route)return $"F{m.SandboxFrame} | Own roster places army {own.ArmyGuid} at ({own.Column},{own.Row}). "+
            "No matching map marker is shown. Occupancy is unconfirmed. Check map_hex and the military panel";
        string? operation=MarkerActivity(v,own);
        return $"F{m.SandboxFrame} | Own roster places army {own.ArmyGuid} at ({own.Column},{own.Row}), "+
            "but the visible tile has no army marker. Occupancy is unconfirmed. "+operation+
            "Refresh the military panel and inspect these coordinates with map_hex before targeting.";
    }

    private static string? MarkerActivity(EmpireCompleteHumanView v,ArmyCompleteState army)
    {
        if(army.State!="Ransacking" || army.OwnCondition is not {OwnRosterVerified:true,IsLockedByBattle:false,HasGoToAction:false} ||
            army.GoToDestinationTileIndex!=null || v.Military.ActiveRansacks==null || v.Military.CompletedRansacks==null ||
            v.Military.CompletedRansacks.Any(r=>r==null || r.ArmyGuid==army.ArmyGuid && r.TileIndex==army.TileIndex &&
                r.TurnCompleted==v.Meta.Turn) || v.Military.ActiveRansacks.Any(r=>r==null) ||
            v.Military.ActiveRansacks.Where(r=>r.ArmyGuid==army.ArmyGuid || r.TileIndex==army.TileIndex).Take(2).ToArray()
                is not [var ongoing] || ongoing.ArmyGuid!=army.ArmyGuid || ongoing.ArmyEmpireIndex!=v.Meta.EmpireIndex ||
            ongoing.TileIndex!=army.TileIndex || ongoing.Column!=army.Column || ongoing.Row!=army.Row ||
            ongoing.TargetType!="District" || ongoing.TurnCompleted!=null || ongoing.InitialDuration<1 ||
            ongoing.RemainingTurns<1 || ongoing.RemainingTurns>ongoing.InitialDuration ||
            army.OvertimeRemainingTurns is int clock && clock!=ongoing.RemainingTurns ||
            string.IsNullOrWhiteSpace(ongoing.DistrictDefinitionName) ||
            ongoing.DistrictDefinitionName.Trim()!=ongoing.DistrictDefinitionName ||
            ongoing.DistrictDefinitionName.Equals("Unknown",StringComparison.OrdinalIgnoreCase) ||
            ongoing.DistrictDefinitionName.Equals("None",StringComparison.OrdinalIgnoreCase) ||
            FieldIdentity.Visible(v,army.TileIndex) is not {VisibleArmyGuid:0,VisibleDistrictGuid:>0} site ||
            site.DistrictName!=ongoing.DistrictDefinitionName ||
            v.Map.ExploredHexTiles.Count(h=>h?.VisibleDistrictGuid==site.VisibleDistrictGuid)!=1 ||
            v.Map.ExploredTerritories?.Where(r=>r?.TerritoryIndex==site.TerritoryIndex).Take(2).ToArray() is not [var region] ||
            site.TerritoryIndex<0 || region.OwnerEmpireIndex<0 || region.OwnerEmpireIndex!=ongoing.TargetEmpireIndex ||
            region.OwnerEmpireIndex==v.Meta.EmpireIndex)return null;
        // A public marker elsewhere or a unit in two own rosters makes the activity ambiguous.
        bool Overlap(UnitCompleteState unit)=>unit?.UnitGuid is ulong id && army.Units.Any(u=>u.UnitGuid==id);
        if(v.Map.ExploredHexTiles.Any(h=>h?.VisibilityState=="LiveVisible" && h.VisibleArmyGuid==army.ArmyGuid) ||
            v.Military.OwnArmies.Any(a=>a!=army && a?.Units?.Any(Overlap)==true) ||
            v.Military.OwnSquadrons?.Any(s=>s?.Units?.Any(Overlap)==true)==true)return null;
        return FormattableString.Invariant($"Your active operations list this army ransacking here, {ongoing.RemainingTurns} turn(s) remaining. Completion and rewards are unconfirmed. ");
    }
}
