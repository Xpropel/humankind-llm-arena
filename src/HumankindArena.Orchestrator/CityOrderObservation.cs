using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// An operator journal of the selected player's two observations. No lookups,
// raw arguments, names supplied by a caller, project seals or hidden pool IDs.
internal static partial class CityOrderObservation
{
    private static T? One<T>(IEnumerable<T>? rows,Func<T,bool> match) where T:class =>
        rows?.Where(x=>x!=null && match(x)).Take(2).ToArray() is [var row] ? row : null;

    private static object? Card(EmpireCompleteHumanView view,string? name)
    {
        if (string.IsNullOrWhiteSpace(name) ||
            One(view.WondersAndProjects?.ArtificialWonders,w=>w.DefinitionName==name) is not {} card ||
            card.ClaimCheckKnown!=true)return null;
        int me=view.Meta.EmpireIndex;
        bool own=card.IsClaimedByViewer && card.ClaimerEmpireIndex==me && card.ClaimedByEmpireIndex==me;
        bool free=!card.IsClaimedByViewer && card.Status=="Unclaimed" &&
            card.ClaimerEmpireIndex is not >=0 && card.ClaimedByEmpireIndex is not >=0;
        if (!own && !free)return null;
        return new {card.DefinitionName,card.Status,card.IsClaimedByViewer,card.CanClaimNow,card.ClaimFailureFlags,
            card.UnclaimAvailabilityKnown,card.CanUnclaimNow,card.UnclaimFailureFlags,
            view.WondersAndProjects!.ClaimInfluenceExact};
    }

    private static object? Project(EmpireCompleteHumanView view,SettlementCompleteState city,string? name,bool participation)
    {
        if (string.IsNullOrWhiteSpace(name))return null;
        var project=One(view.WondersAndProjects?.EmpireWideConstructions,p=>p.IsAllocated && p.VisibleSiteOnly==false &&
            p.EmpireIndex==view.Meta.EmpireIndex && (participation?p.ParticipationDefinitionName:p.DefinitionName)==name);
        if (project==null)return null;
        bool? funding=null;
        if (project.ParticipantsObserved==true && project.ParticipatingSettlementGuids is {} members &&
            members.Distinct().Count()==members.Count && !members.Contains(0UL))
            funding=members.Contains(city.SettlementGuid);
        return new {project.DefinitionName,project.ParticipationDefinitionName,project.EmpireIndex,project.Status,project.TileIndex,
            project.CostExact,project.InvestedExact,project.ProductionGainPerTurnExact,project.IsFrozen,
            project.ParticipantsObserved,SelectedCityFunding=funding};
    }

    private static object? Quote(SettlementCompleteState city,string? name,bool directProject)
    {
        if (string.IsNullOrWhiteSpace(name) || One(city.AvailableConstructions,a=>a.DefinitionName==name) is not {} row)
            return null;
        var ui=row.UiBuyoutPrices;
        if(directProject)
        {
            if(row is not {Category:"EmpireWideConstructionParticipation",IsSharedParticipation:true,
               IsPositionable:false})return null;
            return new {row.DefinitionName,row.Category,row.IsSharedParticipation,row.IsPositionable,
                row.IsAvailable,row.FailureFlags,row.FullFailureFlags,row.ProductionCostExact,row.BuyoutInputs,
                row.CanAffordPopulationBuyout,row.PopulationInstantExact,row.BuyoutPopulationExact,
                PopulationInstantCost=ui?.PopulationInstantCost,Population=ui?.TotalBuyoutWithPopulationCost};
        }
        return new {row.DefinitionName,row.IsAvailable,row.FailureFlags,row.ProductionCostExact,
            Money=CatalogQuote.Currency(row,"Money")==true ? ui?.TotalBuyoutWithMoneyCost : null,
            Influence=CatalogQuote.Currency(row,"Influence")==true ? ui?.TotalBuyoutWithInfluenceCost : null,
            Population=CatalogQuote.Currency(row,"Population")==true ? ui?.TotalBuyoutWithPopulationCost : null};
    }

    private static object? Deposit(EmpireCompleteHumanView view,SettlementCompleteState city,int? tile,string? item)
    {
        if (string.IsNullOrWhiteSpace(item) || tile is not >=0 || Site(view,city,tile)==null ||
            One(city.DepositDevelopmentOptions,x=>x.TileIndex==tile && x.ExtractorDefinitionName==item) is not {} d)return null;
        var permit=DepositPermission.Read(city,d);
        return new {d.TileIndex,d.TerritoryIndex,d.ExtractorDefinitionName,d.IsAvailable,d.IsPlacementValid,d.AlreadyExtracted,
            CanBuyWithMoney=permit.Money,CanBuyWithInfluence=permit.Influence,CanBuyWithPopulation=permit.Population,
            d.PurchaseChecks,d.CanAffordMoney,d.CanAffordInfluence,d.CanAffordPopulation,d.CanAffordMoneyInstant,
            Money=permit.Money==true?d.MoneyTotalExact:null,
            Influence=permit.Influence==true?d.InfluenceTotalExact:null,
            Population=permit.Population==true?d.PopulationCost:null};
    }

    private static object? Workforce(SettlementCompleteState city)
    {
        if (city.Status!="City" || CityReadings.Workforce(city.Workplaces) is not {} jobs ||
            city.UiInputs!=null && jobs.Assigned!=city.UiInputs.AssignedPopulation)return null;
        return city.Workplaces.Select(x=>new {x.WorkplaceType,x.AssignedPopulation,x.MaxSlots}).ToArray();
    }

    // A tool can change the selected city's quote without changing its construction ID.
    // Keep the observed button states separate from the payment and the validator result.
    private static object? CurrentPurchase(EmpireCompleteHumanView view,SettlementCompleteState city)
    {
        var queue=city.ConstructionQueue;
        if (city.Status!="City" || queue==null || city.ObservedConstructionQueueLength!=queue.Count ||
            queue.Count==0 || QueueIdentity.For(view,city.SettlementGuid)==null ||
            One(queue,q=>q.QueueIndex==0) is not {ConstructionId:>0,Presentation:{} ui} item)return null;
        bool population=ui.PopulationButtonVisible==true && ui.PopulationAllowed;
        return new {item.ConstructionId,item.DefinitionName,ui.FailureFlags,ui.Frozen,ui.InitialPopulationAffordable,
            ui.MoneyAllowed,MoneyAffordable=ui.MoneyAllowed?(bool?)ui.MoneyAffordable:null,
            Money=ui.MoneyAllowed?item.BuyoutMoneyExact:null,
            ui.InfluenceAllowed,InfluenceAffordable=ui.InfluenceAllowed?(bool?)ui.InfluenceAffordable:null,
            Influence=ui.InfluenceAllowed?ui.InfluenceCostExact:null,ui.PopulationButtonVisible,
            PopulationAffordable=population?(bool?)ui.PopulationAffordable:null,
            Population=population?item.BuyoutPopulationExact:null};
    }

    private static object? Land(EmpireCompleteHumanView view,SettlementCompleteState city,int area)
    {
        var territory=One(view.Map?.ExploredTerritories,t=>t.TerritoryIndex==area);
        var owned=territory?.OwnerEmpireIndex==view.Meta.EmpireIndex
            ? One(view.Settlements,c=>c.SettlementGuid==territory.SettlementGuid && c.SettlementGuid>0 &&
                (c.MainTerritoryIndex==area || c.AttachedTerritoryIndices?.Contains(area)==true)) : null;
        var link=One(city.AttachableTerritories,t=>t.TerritoryIndex==area);
        return new {TerritoryIndex=owned==null?(int?)null:territory!.TerritoryIndex,
            Controller=owned?.SettlementGuid,SettlementStatus=owned?.Status,
            Attached=city.AttachedTerritoryIndices?.Contains(area),
            Offer=owned?.Status=="Camp" && link!=null && link.CampSettlementGuid==owned.SettlementGuid
                ? new {link.CampSettlementGuid,link.AttachCurrency,link.AttachCostExact,link.FailureFlags,link.CanAttachNow} : null};
    }

    private static object? Site(EmpireCompleteHumanView view,SettlementCompleteState city,int? tile)
    {
        if (tile is not >=0 || view.Map?.ExploredHexTiles==null || view.Map.ExploredTerritories==null ||
            city.AttachedTerritoryIndices==null || !EditableQueueToolHandler.CurrentSite(view,city,tile.Value,out int area))return null;
        var district=One(city.Districts,d=>d.TileIndex==tile);
        return new {TileIndex=tile,TerritoryIndex=area,
            District=district==null?null:new {district.DistrictGuid,district.DefinitionName,district.Status}};
    }

    internal static object? Select(EmpireCompleteHumanView view,GameActionCommandDto cmd,EmpireCompleteHumanView input)
    {
        var p=cmd.Parameters;
        if (p==null || view.Economy==null)return null;
        var balances=new {view.Economy.MoneyStockExact,view.Economy.InfluenceStockExact};
        var era=view.EraAndCulture;
        var action=cmd.ActionType;
        switch (action)
        {
            case "evolve_culture":case "adopt_culture":case "transcend_culture":
            case "confirm_culture_change":case "cancel_culture_change":
                if (era==null)return null;
                var pending=era.NextFactionChoice;
                return new {cmd.ActionId,era.CurrentEraIndex,era.CurrentFactionName,era.HasChosenNextFaction,
                    era.NextFactionName,era.IsNextFactionConfirmed,CanConfirm=pending?.CanConfirm,CanCancel=pending?.CanCancel,
                    FirstObservedPendingTurn=pending?.FirstObservedPendingTurn};
            case "claim_wonder":case "unclaim_wonder":
                var card=Card(view,p.GetValueOrDefault("wonderName"));
                return card==null?null:new {cmd.ActionId,Balances=balances,Wonder=card};
            case "use_affinity_ability":
                if (AffinityChoices.Selected(view,p.GetValueOrDefault("ability")??"",p) is not {} choice)return null;
                return new {cmd.ActionId,Balances=balances,choice.TargetId,choice.FailureFlags,choice.CityOrderValid,
                    choice.PopulationGain,choice.PopulationCost,choice.InfluenceCost,choice.MoneyCost,choice.CooldownTurns,
                    choice.ToggledOn,choice.MinActiveLockTurns,choice.ActiveTurnsRemaining,choice.Annexing,choice.TerritoryActionTurns};
            case "attach_territory_to_city":case "detach_territory_from_city":case "evolve_outpost_to_city":
            case "adjust_workplace_population":
            case "enqueue_construction":case "remove_construction":case "reorder_construction":
            case "buyout_available_construction":case "buyout_construction":case "start_empire_wide_construction":
            case "participate_shared_project":case "leave_shared_project":break;
            default:return null;
        }
        ulong? Id(string key)=>ulong.TryParse(p.GetValueOrDefault(key),NumberStyles.None,CultureInfo.InvariantCulture,
            out var value) && value!=0?value:null;
        int? Index(string key)=>int.TryParse(p.GetValueOrDefault(key),NumberStyles.None,CultureInfo.InvariantCulture,
            out var value)?value:null;
        bool land=action is "attach_territory_to_city" or "detach_territory_from_city";
        var id=Id(land?"citySettlementGuid":"settlementGuid");
        if (!id.HasValue || One(view.Settlements,s=>s.SettlementGuid==id) is not {} city)return null;
        if (action=="adjust_workplace_population")
            return new {cmd.ActionId,city.SettlementGuid,Workplaces=Workforce(city)};
        if (land && Index("territoryIndex") is int area)
            return new {cmd.ActionId,Balances=balances,city.SettlementGuid,city.MainTerritoryIndex,Land=Land(view,city,area),
                city.ObservedConstructionQueueLength,CurrentPurchase=CurrentPurchase(view,city),Workplaces=Workforce(city)};
        if (land)return null;
        if (action=="evolve_outpost_to_city")
            return new {cmd.ActionId,Balances=balances,city.SettlementGuid,city.Status,city.MainTerritoryIndex,
                Price=city.EvolveCityAction?.CostExact,Currency=city.EvolveCityAction?.CurrencyType};

        string? name=p.GetValueOrDefault("constructibleName");
        int? tile=Index("tileIndex");
        // The transient direct row is created and removed inside the order.
        // Bind the input catalog first, then read each frame independently.
        bool directProject=action=="buyout_available_construction" && p.Count==3 &&
            p.GetValueOrDefault("currency")=="Population" && !string.IsNullOrWhiteSpace(name) &&
            PlayerViewBoundary.SameFrameScope(input,view) && input.Meta.BridgeVersion==view.Meta.BridgeVersion &&
            input.Meta.SandboxFrame>=0 && input.Meta.SandboxFrame<=view.Meta.SandboxFrame &&
            !input.Meta.WorldSeed.HasValue && !view.Meta.WorldSeed.HasValue &&
            input.UnavailableSections?.Count==0 && view.UnavailableSections?.Count==0 && city.Status=="City" &&
            One(input.Settlements,c=>c.SettlementGuid==id) is {Status:"City"} original &&
            One(original.AvailableConstructions,c=>c.DefinitionName==name) is
                {IsSharedParticipation:true,Category:"EmpireWideConstructionParticipation",IsPositionable:false};
        bool projectPurchase=directProject;
        if (action=="buyout_construction")
        {
            if (input.UnavailableSections is not {Count:0} || Id("constructionId") is not ulong selected ||
                Index("constructionIndex") is not int index ||
                One(input.Settlements,s=>s.SettlementGuid==id) is not {} source ||
                One(source.ConstructionQueue,r=>r.ConstructionId==selected) is not {} row || row.QueueIndex!=index)return null;
            name=row.DefinitionName;
            tile=row.TargetTileIndex;
            projectPurchase=row.Category=="EmpireWideConstructionParticipation" && index==0 &&
                p.GetValueOrDefault("currency")=="Population";
        }
        var queue=city.ConstructionQueue;
        bool verified=queue!=null && city.ObservedConstructionQueueLength==queue.Count &&
            (queue.Count==0 || QueueIdentity.For(view,id)!=null);
        bool? built=null;
        if (city.BuiltInfrastructuresObserved==true && city.BuiltInfrastructures!=null && !string.IsNullOrWhiteSpace(name))
            built=city.BuiltInfrastructures.Any(x=>x?.DefinitionName==name);
        bool participates=projectPurchase || action is "participate_shared_project" or "leave_shared_project";
        return new {cmd.ActionId,Balances=balances,city.SettlementGuid,city.Status,city.MainTerritoryIndex,
            Population=CityReadings.Population(city),PopulationExact=city.LiveMeasures?.ExactYields?.Population,
            city.ObservedConstructionQueueLength,
            CurrentPurchase=action is "buyout_available_construction" or "buyout_construction" ? CurrentPurchase(view,city) : null,
            Workplaces=action is "buyout_available_construction" or "buyout_construction" ? Workforce(city) : null,
            Queue=verified?queue!.OrderBy(q=>q.QueueIndex).Select(q=>new {q.QueueIndex,q.ConstructionId,
                q.DefinitionName,q.Category,q.TargetTileIndex,q.ProductionCostExact,q.InvestedProductionExact,
                Money=q.Presentation?.MoneyAllowed==true ? q.BuyoutMoneyExact : null,
                Influence=q.Presentation?.InfluenceAllowed==true ? q.Presentation.InfluenceCostExact : null,
                Population=q.Presentation?.PopulationButtonVisible==true ? q.BuyoutPopulationExact : null}).ToArray():null,
            Catalog=Quote(city,name,directProject),SelectedInfrastructureBuilt=built,Site=Site(view,city,tile),
            Deposit=action=="buyout_available_construction" ? Deposit(view,city,tile,name) : null,
            SelectedPayment=action=="buyout_available_construction" ? SelectedPayment(view,input,city,p,tile,name) : null,
            Project=participates || action=="start_empire_wide_construction" ? Project(view,city,name,participates) : null};
    }
}
