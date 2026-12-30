using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    internal const string RouteCommittedInTransitTag = "RouteCommittedInTransit";
    internal const string SettleTurnPendingTag = "SettleTurnPending";

    internal static string NewSiteReadback(SettlementCompleteState site)
    {
        string label=site.Status=="BeingSettled"?"Started outpost construction":$"Founded {site.Status}";
        string progress=site.Status=="BeingSettled"?
            " Construction is still in progress. Check this settlement again before using camp actions.":"";
        return $"{label} settlementId={site.SettlementGuid} at ({site.Column},{site.Row}) in territory {site.MainTerritoryIndex}. Status {site.Status}."+progress;
    }

    internal static bool IsVerifiedInTransitGoToAndSettle(
        GameActionCommandDto cmd,
        GameActionResultDto ticket,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after)
    {
        if (ticket.OrderType != "OrderGoToAndSettle" || cmd.Parameters == null ||
            string.IsNullOrWhiteSpace(cmd.ActionId) || cmd.ActionId!=ticket.ActionId ||
            cmd.ActionType!="goto_and_settle" || ticket.ActionType!=cmd.ActionType ||
            ticket.IsTimeout || !ticket.Succeeded || ticket.PostOrderResponse!="Valid" ||
            ticket.PostOrderResponseValue is not (null or 1) || HasEngineFailureFlags(ticket) ||
            before?.Meta==null || after?.Meta==null || string.IsNullOrWhiteSpace(before.Meta.GameId) ||
            string.IsNullOrWhiteSpace(before.Meta.LoadId) || before.Meta.GameId!=after.Meta.GameId ||
            before.Meta.LoadId!=after.Meta.LoadId || before.Meta.Turn!=after.Meta.Turn ||
            before.Meta.EmpireIndex!=after.Meta.EmpireIndex || before.Meta.SandboxFrame>=after.Meta.SandboxFrame) return false;
        if (!cmd.Parameters.TryGetValue("tileIndex", out string? tileRaw) || !int.TryParse(tileRaw, out int tile) || tile < 0) return false;
        if (!cmd.Parameters.TryGetValue("armyGuid", out string? founderRaw) || !ulong.TryParse(founderRaw, out ulong founder) || founder == 0UL) return false;
        return FieldIdentity.Army(before, founder) is { } actor &&
            actor.GoToDestinationTileIndex != tile &&
            FieldIdentity.Army(after, founder) is { } travelling &&
            travelling.TileIndex != tile &&
            travelling.GoToDestinationTileIndex == tile &&
            travelling.OwnCondition?.HasGoToAction == true;
    }

    internal static bool IsLikelyCommittedArmySettle(
        GameActionCommandDto cmd,
        GameActionResultDto ticket,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after)
    {
        if (ticket.OrderType != "OrderArmySettle" || !ticket.Succeeded || cmd.Parameters == null) return false;
        if (!cmd.Parameters.TryGetValue("tileIndex", out string? tileRaw) || !int.TryParse(tileRaw, out int tile) || tile < 0) return false;
        if (!cmd.Parameters.TryGetValue("armyGuid", out string? founderRaw) || !ulong.TryParse(founderRaw, out ulong founder) || founder == 0UL) return false;
        if (after.Settlements?.Any(s => s != null && s.TileIndex == tile) == true) return false;
        var bArmy = FieldIdentity.Army(before, founder);
        var aArmy = FieldIdentity.Army(after, founder);
        if (bArmy == null || aArmy == null || bArmy.TileIndex != tile || aArmy.TileIndex != tile) return false;
        float? bMp = EnginePanelInspector.RemainingMovement(bArmy);
        float? aMp = EnginePanelInspector.RemainingMovement(aArmy);
        decimal? bInf = BalanceReading.Influence(before.Economy);
        decimal? aInf = BalanceReading.Influence(after.Economy);
        return bMp is > 0f && aMp is 0f && bInf.HasValue && aInf.HasValue && aInf.Value < bInf.Value;
    }

    private static (OrderOutcomeKind Outcome,string Feedback)? TerritoryEvidence(string action,GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if (action is not ("attach_territory_to_city" or "detach_territory_from_city" or
            "evolve_outpost_to_city" or "found_outpost" or "goto_and_settle") || !PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion))return null;
        var wait=(OrderOutcomeKind.PendingOrUnverified,"The exact territory change is not visible yet. Recheck your city or outpost before another order.");
        if (before.Meta==null || after.Meta==null ||
            before.UnavailableSections?.Count!=0 || after.UnavailableSections?.Count!=0 ||
            after.Meta.SandboxFrame<=before.Meta.SandboxFrame ||
            before.Settlements==null || after.Settlements==null ||
            before.Settlements.Any(s=>s==null) || after.Settlements.Any(s=>s==null))return wait;
        ulong Id(string key)=>ulong.TryParse(cmd.Parameters.GetValueOrDefault(key),out var x) ? x : 0;
        int Number(string key)=>int.TryParse(cmd.Parameters.GetValueOrDefault(key),out var x) ? x : -1;
        var prior=before.Settlements;var current=after.Settlements;
        bool currentProtocol=ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,19);
        string change=$"Influence {TreasuryReading.Stock(BalanceReading.Influence(before.Economy))} -> "+
            $"{TreasuryReading.Stock(BalanceReading.Influence(after.Economy))}, "+
            $"Money {TreasuryReading.Stock(BalanceReading.Money(before.Economy))} -> "+
            $"{TreasuryReading.Stock(BalanceReading.Money(after.Economy))} (all balance changes).";
        if (action is "found_outpost" or "goto_and_settle")
        {
            var tile=Number("tileIndex");
            ulong founder=Id("armyGuid");
            if (cmd.Parameters.ContainsKey(SettlementCursorBinding.Evidence) &&
                (action!="goto_and_settle" || !SettlementCursorBinding.Bound(before,cmd.Parameters)))return wait;
            if (!bool.TryParse(cmd.Parameters.GetValueOrDefault("convertIntoCity"),out var convert) ||
                tile<0 || tile>=(long)before.Meta.WorldWidth*before.Meta.WorldHeight ||
                FieldIdentity.Army(before,founder) is not {} actor || action=="found_outpost" && actor.TileIndex!=tile ||
                !BoundNativeChange(cmd,ticket,action=="goto_and_settle"?"OrderGoToAndSettle":
                    convert?"OrderArmyConvertToCity":"OrderArmySettle",before,after))return wait;
            var sites=current.Where(s=>s.TileIndex==tile).Take(2).ToArray();
            if (sites.Length==1 && sites[0] is {SettlementGuid:>0} site &&
                (!currentProtocol || ConsistentNativeResult(ticket) && IdentifiedObservation(before) &&
                 SettlementCellAgrees(before,after,actor,site,tile)) &&
                (convert?site.Status=="City":site.Status is "Camp" or "BeingSettled") &&
                !prior.Any(old=>old.SettlementGuid==site.SettlementGuid || old.TileIndex==tile) &&
                current.Count(c=>c.SettlementGuid==site.SettlementGuid)==1 &&
                (after.Military?.OwnArmies?.Any(a=>a?.ArmyGuid==founder)!=true || FieldIdentity.Army(after,founder)?.TileIndex==tile))
                return (OrderOutcomeKind.Applied,NewSiteReadback(site)+" "+change+
                    FoundingMovement.Observation(before,after,action,ticket.OrderType,founder,tile));
            // A multi-turn approach is a movement commitment and cannot prove a new settlement.
            if (IsVerifiedInTransitGoToAndSettle(cmd,ticket,before,after) &&
                (!currentProtocol || ConsistentNativeResult(ticket)))
                return (OrderOutcomeKind.PendingOrUnverified,$"[{RouteCommittedInTransitTag}] Army {founder} has a route to tile {tile}. "+
                    "Arrival and settlement remain unconfirmed. Check progress before another order."+
                    FoundingMovement.Travelling(before,after,founder,tile,camp:!convert && cmd.Parameters.Count==4 &&
                        Number("maxTurns")>0 && ticket.PostOrderResponseValue==1 && ticket.PathResultStatus=="Success"));
            if (action == "goto_and_settle" && RememberedApproach(cmd, ticket, before, after, founder, tile) is {} reading)
                return (OrderOutcomeKind.PendingOrUnverified, reading);
            if (action == "goto_and_settle" && FoundingBattleNotice(cmd, ticket, before, after, actor, tile) is {} notice)
                return (OrderOutcomeKind.PendingOrUnverified, notice);
            if (action == "goto_and_settle" && actor.GoToDestinationTileIndex == tile &&
                ExistingCampDestination(cmd, ticket, before, after) is {} unchanged)
                return (OrderOutcomeKind.PendingOrUnverified, unchanged);
            if (action == "goto_and_settle" && CampStride(cmd, ticket, before, after) is {} stride)
                return (OrderOutcomeKind.PendingOrUnverified, stride);
            // OrderArmySettle sets no GoTo state; BeingSettled can appear after the post_verify frame window.
            if (IsLikelyCommittedArmySettle(cmd,ticket,before,after))
                return (OrderOutcomeKind.PendingOrUnverified,$"[{SettleTurnPendingTag}] Army {founder} committed movement and Influence for OrderArmySettle at tile {tile}, but the BeingSettled camp is not visible on this frame yet. Check the next frame or turn before retrying.");
            return wait;
        }
        if (currentProtocol)
        {
            string order=action switch
            {
                "evolve_outpost_to_city"=>"OrderSettlementEvolveToCity",
                "attach_territory_to_city"=>"OrderAttachTerritoryToCity",
                "detach_territory_from_city"=>"OrderDetachTerritoryFromCity",
                _=>""
            };
            ulong selected=Id(action=="evolve_outpost_to_city"?"settlementGuid":"citySettlementGuid");
            if (!BoundNativeChange(cmd,ticket,order,before,after) || selected==0 ||
                string.IsNullOrWhiteSpace(before.Meta.GameId) || string.IsNullOrWhiteSpace(before.Meta.LoadId) ||
                prior.Count(s=>s.SettlementGuid==selected)!=1 || current.Count(s=>s.SettlementGuid==selected)!=1)
                return wait;
        }
        if (action=="evolve_outpost_to_city")
        {
            ulong id=Id("settlementGuid");
            var old=prior.FirstOrDefault(s=>s.SettlementGuid==id && s.Status=="Camp");
            if (id==0 || old==null || prior.Count(s=>s.SettlementGuid==id)!=1 || current.Count(s=>s.SettlementGuid==id)!=1 ||
                ticket.OrderType!="OrderSettlementEvolveToCity" ||
                current.FirstOrDefault(s=>s.SettlementGuid==id && s.MainTerritoryIndex==old.MainTerritoryIndex) is not {} next)return wait;
            if (ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) &&
                (!ConsistentNativeResult(ticket) || old.TileIndex!=next.TileIndex ||
                 !SiteObservation(before,old) || !SiteObservation(after,next)))
                return (OrderOutcomeKind.PendingOrUnverified,
                    "The upgrade receipt or settlement location is inconsistent. Recheck this settlement before another order.");
            if (next.Status=="Evolving")
                return (OrderOutcomeKind.Applied,$"Outpost {id} has started evolving. Still awaiting city completion. {change}");
            if (next.Status!="City")return wait;
            var repriced=OtherCampPrices(before,after,id);
            return (OrderOutcomeKind.Applied,$"Outpost {id} is now cityId={id} in territory {old.MainTerritoryIndex}. {change}"+repriced+
                DepositAfterEvolution.Note(before,after,old,next)+UpgradeResidents(before,after,old,next));
        }
        ulong city=Id("citySettlementGuid");
        var from=prior.FirstOrDefault(s=>s.SettlementGuid==city && s.Status=="City");
        var to=current.FirstOrDefault(s=>s.SettlementGuid==city && s.Status=="City");
        int area=Number("territoryIndex");
        if (city==0 || from==null || to==null || prior.Count(s=>s.SettlementGuid==city)!=1 ||
            current.Count(s=>s.SettlementGuid==city)!=1 || area<0 || from.MainTerritoryIndex==area ||
            from.MainTerritoryIndex!=to.MainTerritoryIndex)return wait;
        if (action=="attach_territory_to_city")
        {
            ulong camp=Id("campSettlementGuid");
            if (prior.Count(s=>s.SettlementGuid==camp)!=1 ||
                to.AttachedTerritoryIndices==null || from.AttachedTerritoryIndices==null ||
                to.AttachedTerritoryIndices.Count(i=>i==area)!=1)return wait;
            if (ticket.OrderType!="OrderAttachTerritoryToCity" || camp==0 ||
                !prior.Any(s=>s.SettlementGuid==camp && s.Status=="Camp" && s.MainTerritoryIndex==area) ||
                current.Any(s=>s.SettlementGuid==camp) || from.AttachedTerritoryIndices.Contains(area) ||
                !to.AttachedTerritoryIndices.Contains(area))return wait;
            string detail="";
            if(ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) &&
                (!AttachedSiteReady(cmd,before,after,city,camp,out detail) ||
                 (detail.Length>0 || ticket.PostOrderResponseValue.HasValue) && !ConsistentNativeResult(ticket)))return wait;
            return (OrderOutcomeKind.Applied,$"Outpost {camp} in territory {area} joined city {city}. "+
                $"Stability target {from.StabilityTarget:0.###} -> {to.StabilityTarget:0.###}. {change}"+detail);
        }
        if (from.AttachedTerritoryIndices==null || to.AttachedTerritoryIndices==null ||
            from.AttachedTerritoryIndices.Count(i=>i==area)!=1 ||
            current.Count(s=>s.Status=="Camp" && s.MainTerritoryIndex==area)!=1)return wait;
        var restored=current.FirstOrDefault(s=>s.SettlementGuid>0 && s.MainTerritoryIndex==area &&
            s.Status=="Camp" && !prior.Any(t=>t.SettlementGuid==s.SettlementGuid));
        if (ticket.OrderType!="OrderDetachTerritoryFromCity" || restored==null ||
            current.Count(s=>s.SettlementGuid==restored.SettlementGuid)!=1 ||
            !from.AttachedTerritoryIndices.Contains(area) || to.AttachedTerritoryIndices.Contains(area))return wait;
        return (OrderOutcomeKind.Applied,$"Territory {area} detached from city {city}. New outpostId={restored.SettlementGuid}. {change}");
    }
}
