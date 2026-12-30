using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // ExecuteSteps has already matched the single dispatch to the seat, turn and command.
    // A definitive rejection keeps the input view. It supplies no new map observation.
    internal static string? PlacementBattleNotice(EmpireCompleteHumanView view,
        EditableQueueToolHandler.QueuePlan plan, GameActionCommandDto cmd, GameActionResultDto ticket)
    {
        if (plan is not { Research:false, City:>0, Operation:"add" or "top", Orders:[var selected] } ||
            !ReferenceEquals(selected,cmd) || cmd is not { ActionType:"enqueue_construction", Parameters:{ Count:4 } p } ||
            string.IsNullOrWhiteSpace(cmd.ActionId) ||
            ticket is not { Succeeded:false, IsTimeout:false, OutcomeKind:OrderOutcomeKind.Failed,
                OrderType:"OrderEnqueueConstructible", OrderResponse:"Invalid", PostOrderResponse:"Invalid",
                PostOrderResponseValue:2, FailureCode:null, EngineFailureFlags:null or { Count:0 },
                SubmittedTargetKind:null, SubmittedTargetTile:null, SubmittedVisibleSettlement:null,
                ValidationStatus:"Rechecked", ValidationReadings:[
                    { Source:"DepartmentOfIndustry.ValidateOrderEnqueueConstructible", Accepted:false,
                        OwnUnitId:null, ProviderEmpireIndex:null, Masks:null, Conditions:null, CampPrice:null },
                    { Source:"AvailableConstruction.FailureFlags", Accepted:null, ProviderEmpireIndex:-1,
                        OwnUnitId:null, Conditions:null, CampPrice:null,
                        Masks:[{ EnumType:"ConstructionFailureFlags", MaskHex:"0x0", Names:[] }] }] } ||
            ticket.ActionId!=cmd.ActionId || ticket.ActionType!=cmd.ActionType ||
            view?.Meta is not { IsAlive:true, EmpireGuid:>0, WorldSeed:null, Turn:>0,
                EmpireIndex:>=0, SeatObservationSequence:>0 } m ||
            m.BridgeVersion!=ArenaRelease.Current || m.EmpireIndex>=m.NumberOfMajorEmpires ||
            !IdentifiedObservation(view) || m.CapturedAtUtc==default || ticket.ValidationFrame!=m.SandboxFrame ||
            view.UnavailableSections is not { Count:0 }) return null;

        if (!p.TryGetValue("settlementGuid",out var id) || id!=plan.City.ToString(CultureInfo.InvariantCulture) ||
            !p.TryGetValue("atTop",out var top) || top!=(plan.Operation=="top" ? "true" : "false") ||
            !p.TryGetValue("constructibleName",out var item) || !FormationButtonChecks.Identifier(item) ||
            !p.TryGetValue("tileIndex",out var raw) || !int.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out int tile) ||
            raw!=tile.ToString(CultureInfo.InvariantCulture)) return null;

        // The bridge's optional post-rejection diagnostic can name a different site
        // or be unavailable. Require its exact site and definition, never echo its text.
        string suffix=$"[ConstructibleIsValid=false(tile={raw}, def={item}, tileArmy=none, tileDistrict=none)]";
        if (ticket.Message is not { Length:>0 } message || !message.EndsWith(suffix,StringComparison.Ordinal) ||
            message.IndexOf("ConstructibleIsValid=",StringComparison.Ordinal)!=message.Length-suffix.Length+1 ||
            view.Settlements?.Where(s=>s?.SettlementGuid==plan.City).Take(2).ToArray() is not [var city] ||
            city is not { Status:"City", IsAbleToProduce:true, CityFlags:"None", ActiveSiege:null,
                ConstructionQueue:{ } queue, AttachedTerritoryIndices:not null } ||
            queue.Count!=city.ObservedConstructionQueueLength || queue.Any(q=>q==null || q.TargetTileIndex==tile) ||
            !SiteObservation(view,city) || !RouteDisclosure.CurrentCell(view,tile) ||
            view.Map.ExploredTerritories==null || view.Map.ExploredTerritories.Any(t=>t==null) ||
            !EditableQueueToolHandler.CurrentSite(view,city,tile,out int area)) return null;

        int x=tile%m.WorldWidth,y=tile/m.WorldWidth;
        if (city.AvailableConstructions?.Where(c=>c?.DefinitionName==item).Take(2).ToArray() is not
                [{ Category:"ExtensionDistrict", IsAvailable:true, IsPositionable:true, ProviderEmpireIndex:-1,
                   IsEmpireWideConstruction:false, IsSharedParticipation:false, IsArtificialWonder:false,
                   FailureFlags:"None", FullFailureFlags:"None", ValidPlacementTiles:{ } sites }] ||
            sites.Where(s=>s?.TileIndex==tile).Take(2).ToArray() is not [var site] ||
            site.Column!=x || site.Row!=y || site.TerritoryIndex!=area ||
            view.Military?.ActiveBattles is not { Count:>0 } battles || battles.Any(b=>b==null)) return null;

        // Do not use the city center, a nearby unit, a global battle slot or tactical sight.
        var overlaps=battles.Where(b=>b.ViewerTurn?.VisibleArenaTiles?.Contains(tile)==true).Take(2).ToArray();
        if (overlaps is not [var battle] || battle.NativeBattleIndex!=null || !OwnArena(view,battle) ||
            battle.ViewerTurn.BattleSightOnly?.Contains(tile)!=false ||
            battle.ViewerTurn.VisibleArenaTiles.Count(t=>t==tile)!=1) return null;

        return FormattableString.Invariant($"Before submission at F{m.SandboxFrame}, ({x},{y}) was in a visible battle area. The cause of rejection is unknown. Check other sites with map_city(cityId=\"{id}\",previewItem=\"{item}\",compact=true).");
    }
}
