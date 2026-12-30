using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static int? ObservedPeople(SettlementCompleteState city)=>
        city.LiveMeasures?.ExactYields?.Population is decimal total && total>=0 && total<int.MaxValue &&
        decimal.Truncate(total)==total && (float)total==city.Population && total<=16777215 &&
        city.QueuedPopulation==0 && city.LiveMeasures.QueuedPopulation==0 && city.LiveMeasures.InvestedPopulation==0?(int)total:null;

    private static string ObservedPopulationAsset(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        const string order="OrderBuyoutConstructionWithPopulationAt";
        if(ticket.ObservedBuyout is not {Project:null,PopulationInvested:>0,OrderType:order,
            HasBeenBuyWith:"Population",HasBeenBoughtOut:true,Completed:true,FailureFlags:"None",
            MoneyPaidExact:null,InfluencePaidExact:null,OrderCurrencyType:null,
            CompletionMoneyPaidExact:null,CompletionPopulationInvestedExact:null} proof ||
            ticket.PostOrderResponseValue!=1 || HasEngineFailureFlags(ticket) || !string.IsNullOrEmpty(ticket.FailureCode) ||
            !BoundNativeChange(cmd,ticket,order,before,after) || !BuyoutPaymentGuard.Bound(cmd,proof) ||
            proof.ActionId!=cmd.ActionId || proof.DefinitionName is not {Length:>0 and <=100} name ||
            !(proof.TileIndex is >=0 && name.StartsWith("Extension_",StringComparison.Ordinal) ||
              proof.TileIndex==null && name.StartsWith("Infrastructure_",StringComparison.Ordinal)) || name.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_') ||
            before.Meta.BridgeVersion!="0.6.20" || !before.Meta.IsAlive || !after.Meta.IsAlive ||
            before.Meta.WorldSeed.HasValue || after.Meta.WorldSeed.HasValue ||
            before.Meta.CapturedAtUtc==default || after.Meta.CapturedAtUtc<=before.Meta.CapturedAtUtc ||
            string.IsNullOrWhiteSpace(before.Meta.GameId) || string.IsNullOrWhiteSpace(before.Meta.LoadId) ||
            cmd.Parameters is not {Count:4} args || args.GetValueOrDefault("currency")!="Population" ||
            args.GetValueOrDefault("constructionIndex")!="0" ||
            args.GetValueOrDefault("settlementGuid")!=proof.SettlementGuid.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
            args.GetValueOrDefault("constructionId")!=proof.ConstructionId.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
            !HasCompleteBuyoutView(before,proof.SettlementGuid,out var start,out _) || start==null ||
            !HasCompleteBuyoutView(after,proof.SettlementGuid,out var end,out _) || end==null ||
            ObservedPeople(start) is not int left || ObservedPeople(end) is not int right || left-right!=proof.PopulationInvested)return "";
        string asset=proof.TileIndex==null
            ? PopulationInfrastructure(before,after,start,end,proof,left,right)
            : start.ConstructionQueue is [{Category:"ExtensionDistrict"},..]
                ? ObservedQueuedDistrict.OnPopulationPurchase(before,after,start,end,proof) : "";
        if(asset.Length==0)return "";
        return $"\nOwn cityId={proof.SettlementGuid} F{before.Meta.SandboxFrame} -> F{after.Meta.SandboxFrame} | "+
            $"{asset} | Observed population {left} -> {right}."+ObservedPurchaseRates(before,after,start,end);
    }

    // Never promote a net population change to a payment. The processor
    // has already supplied the payment on the first line of the receipt.
    private static string ObservedProjectDistrict(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(ticket.ObservedBuyout is not {Project:{} done,PopulationInvested:>0} proof ||
            ticket.PostOrderResponseValue!=1 || HasEngineFailureFlags(ticket) || !string.IsNullOrEmpty(ticket.FailureCode) ||
            !BoundNativeChange(cmd,ticket,"OrderBuyoutConstructionWithPopulationAt",before,after) ||
            !BuyoutPaymentGuard.Bound(cmd,proof) || before.Meta.BridgeVersion!="0.6.20" ||
            !before.Meta.IsAlive || !after.Meta.IsAlive || string.IsNullOrWhiteSpace(before.Meta.GameId) ||
            string.IsNullOrWhiteSpace(before.Meta.LoadId) ||
            !HasCompleteBuyoutView(before,proof.SettlementGuid,out var start,out _) || start==null ||
            !HasCompleteBuyoutView(after,proof.SettlementGuid,out var end,out _) || end==null)return "";
        bool Selected(EmpireWideConstructionDto p)=>p==null || p.EmpireIndex==proof.ViewerEmpireIndex &&
            (p.DefinitionName==done.DefinitionName || p.ParticipationDefinitionName==proof.DefinitionName);
        if(before.WondersAndProjects?.EmpireWideConstructions?.Where(Selected).Take(2).ToArray() is not [{IsFrozen:false} parent] ||
            after.WondersAndProjects?.EmpireWideConstructions?.Any(Selected)!=false ||
            start.ConstructionQueue is not [{ProductionCostExact:{} cost,InvestedProductionExact:{} invested},..] ||
            cost!=parent.CostExact || invested!=parent.InvestedExact || invested<0 || cost<=invested)return "";

        if(ObservedPeople(start) is not int a || ObservedPeople(end) is not int b || a-b!=proof.PopulationInvested ||
            ObservedQueuedDistrict.OnParentTile(before,after,start,end,proof,parent) is not {Length:>0} asset)return "";
        return $"\nOwn cityId={proof.SettlementGuid} F{before.Meta.SandboxFrame} -> F{after.Meta.SandboxFrame} | "+
            $"{asset} | Observed population {a} -> {b}."+ObservedPurchaseRates(before,after,start,end);
    }

    // These three rates describe the selected city's two observations.
    // Other empires can move between them. Do not infer a cause or a price.
    private static string ObservedPurchaseRates(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        SettlementCompleteState start,SettlementCompleteState end)
    {
        if(start.Status!="City" || end.Status!="City" || start.SettlementGuid==0 ||
            start.SettlementGuid!=end.SettlementGuid || start.TileIndex!=end.TileIndex ||
            start.TileIndex<0 || start.TileIndex>=(long)before.Meta.WorldWidth*before.Meta.WorldHeight ||
            before.Meta.SeatObservationSequence is not >0 || after.Meta.SeatObservationSequence is not >0 ||
            before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence ||
            before.Meta.CapturedAtUtc==default || after.Meta.CapturedAtUtc<=before.Meta.CapturedAtUtc ||
            start.LiveMeasures?.Growth?.Net is not decimal food || end.LiveMeasures?.Growth?.Net is not decimal food2 ||
            start.LiveMeasures.ExactYields is not {Industry:decimal ind,StabilityTarget:decimal st} ||
            end.LiveMeasures.ExactYields is not {Industry:decimal ind2,StabilityTarget:decimal st2} ||
            new[]{food,food2,ind,ind2,st,st2}.Any(x=>decimal.Round(x,3)!=x))return "";
        static string Delta(decimal a,decimal b)=>CityReadings.Text(a)+" -> "+CityReadings.Text(b);
        return $"\nCity rates cityId={start.SettlementGuid} F{before.Meta.SandboxFrame} -> F{after.Meta.SandboxFrame} | "+
            $"Food net/t {Delta(food,food2)} | Industry/t {Delta(ind,ind2)} | Stability target (%) {Delta(st,st2)}.";
    }

    // Added after the processor's receipt has been accepted by BuyoutEvidence.
    // A balance change is a later observation, never a substitute payment.
    private static string ObservedPurchase(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(cmd.ActionType=="buyout_available_construction" && ticket.ObservedBuyout is {Project:null,HasBeenBuyWith:"Population"} paid)
            return paid.TileIndex==null && paid.DefinitionName?.StartsWith("Infrastructure_",StringComparison.Ordinal)==true
                ? ObservedDirectPopulationBuilding(cmd,ticket,before,after)
                : ObservedDirectPopulationDistrict(cmd,ticket,before,after);
        if(cmd.ActionType=="buyout_available_construction" && ticket.ObservedBuyout?.HasBeenBuyWith=="Influence")
            return ObservedCampExtension(cmd,ticket,before,after);
        if(cmd.ActionType=="buyout_construction" && ticket.ObservedBuyout is {Project:null,HasBeenBuyWith:"Population"})
            return ObservedPopulationAsset(cmd,ticket,before,after);
        if(cmd.ActionType=="buyout_construction" && ticket.ObservedBuyout?.Project!=null)
            return ObservedProjectDistrict(cmd,ticket,before,after);
        if (cmd.ActionType is not ("buyout_construction" or "buyout_available_construction") ||
            ticket.ObservedBuyout is not {Project:null,Completed:true,HasBeenBoughtOut:true,MoneyPaidExact:>=0m,
                HasBeenBuyWith:"Money",FailureFlags:"None",ConstructionId:>0,SettlementGuid:>0} proof ||
            proof.ActionId!=cmd.ActionId || ticket.ActionId!=cmd.ActionId || string.IsNullOrWhiteSpace(proof.ActionId) ||
            !PlayerViewBoundary.SameFrameScope(before,after) || before.Meta.SandboxFrame<0 ||
            before.Meta.SandboxFrame>=after.Meta.SandboxFrame || before.Meta.BridgeVersion!=after.Meta.BridgeVersion ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
            string.IsNullOrWhiteSpace(before.Meta.GameId) || string.IsNullOrWhiteSpace(before.Meta.LoadId) ||
            proof.ViewerEmpireIndex!=before.Meta.EmpireIndex || proof.Turn!=before.Meta.Turn ||
            proof.GameId!=before.Meta.GameId || proof.LoadId!=before.Meta.LoadId ||
            !HasCompleteBuyoutView(before,proof.SettlementGuid,out var initial,out _) || initial is not {Status:"City"} ||
            !HasCompleteBuyoutView(after,proof.SettlementGuid,out var latest,out _) || latest is not {Status:"City"} ||
            initial.TileIndex<0 || initial.TileIndex!=latest.TileIndex ||
            proof.DefinitionName is not {Length:>0 and <=120} key || key.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_'))return "";
        int? conversion=null;
        string replacement="";
        var parts=new List<string>();
        if(cmd.ActionType=="buyout_available_construction" && proof.TileIndex.HasValue &&
            key.StartsWith("Extension_",StringComparison.Ordinal) && !cmd.Parameters.ContainsKey("review")){
            string detail=key.StartsWith("Extension_Wondrous_",StringComparison.Ordinal)
                ? ObservedLuxuryUpgrade(cmd,ticket,before,after,initial,latest)
                : DescribeCatalogDistrict(cmd,ticket,before,after,money:true);
            if(detail.Length==0 && key=="Extension_Base_Reforestation")
                detail=ObservedForestTerrain(cmd,ticket,before,after);
            if(detail.Length>0)parts.Add(detail);
        }
        else if(cmd.ActionType=="buyout_construction" &&
            ObservedQueuedDistrict.OnVacantTile(before,after,initial,latest,proof) is {Length:>0} placed)
            parts.Add(placed);
        else if(cmd.ActionType=="buyout_construction" &&
            ObservedQueuedDistrict.OnExploitationTile(before,after,initial,latest,proof) is {Length:>0} changed)
        {
            parts.Add(changed);
            conversion=proof.TileIndex;
        }
        else if(proof.TileIndex is int site && site>=0 && before.Meta.WorldWidth==after.Meta.WorldWidth &&
            before.Meta.WorldHeight==after.Meta.WorldHeight && latest.Districts!=null && initial.Districts!=null &&
            after.Map?.ExploredHexTiles!=null && !after.Map.ExploredHexTiles.Any(t=>t==null) && after.Map.ExploredHexTiles.Count(t=>t.TileIndex==site)==1 &&
            FieldIdentity.Visible(after,site) is {} h && h.DistrictName==key && h.VisibleDistrictGuid>0 &&
            initial.Districts.Where(d=>d?.TileIndex==site).Take(2).ToArray() is [var was] &&
            was.Column==h.Column && was.Row==h.Row && !string.IsNullOrEmpty(was.DefinitionName) && was.DefinitionName!=key &&
            latest.Districts.Where(d=>d?.TileIndex==site).Take(2).ToArray() is [var now] &&
            now.DistrictGuid==h.VisibleDistrictGuid && now.Column==h.Column && now.Row==h.Row && now.DefinitionName==key)
        {
            parts.Add($"District ({h.Column},{h.Row}) now {key}");
            replacement=SameNameReplacementNote(cmd,ticket,before,after,initial,latest,was,now,h);
        }
        if(proof.TileIndex==null && initial.BuiltInfrastructuresObserved==true && latest.BuiltInfrastructuresObserved==true &&
            initial.BuiltInfrastructures!=null && latest.BuiltInfrastructures!=null &&
            initial.BuiltInfrastructures.All(x=>x!=null && x.DefinitionName!=key) &&
            latest.BuiltInfrastructures.Count(x=>x?.DefinitionName==key)==1)
            parts.Add($"Added infrastructure {key}");
        static bool Known(EconomyAndResourcesState? e)=>e is {MoneyStockRaw:not null,MoneyStockExact:not null,FixedPointScale:>0} &&
            BalanceReading.Consistent(e.MoneyStock,e.MoneyStockExact,e.MoneyStockRaw,e.FixedPointScale);
        string repeatable="",faith="";
        if(Known(before.Economy) && Known(after.Economy) && before.Economy.FixedPointScale==after.Economy.FixedPointScale)
        {
            parts.Add(FormattableString.Invariant($"Treasury {before.Economy.MoneyStockExact:G29} -> {after.Economy.MoneyStockExact:G29} Money"));
            if(conversion is int converted)
                faith=EnginePanelInspector.CurrentBuyoutFaith(before,after,initial,latest,converted);
            if(parts.Count==1 && key=="Repeatable_Food")
                repeatable=ObservedFoodBuyout(cmd,ticket,before,after,initial,latest);
            else if(parts.Count==1 && key=="Repeatable_Science")
                repeatable=ObservedScienceBuyout(cmd,ticket,before,after,initial,latest);
        }
        if(parts.Count==0)return "";
        return $"\nOwn cityId={proof.SettlementGuid} F{before.Meta.SandboxFrame} -> F{after.Meta.SandboxFrame} | "+
            string.Join(" | ",parts)+". Other changes may be included."+
                ObservedRecruitment(cmd,ticket,before,after,initial,latest)+repeatable+faith+replacement;
    }
}
