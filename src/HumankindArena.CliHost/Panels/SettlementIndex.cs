using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // A catalog item can pass the filtered check yet retain a full failure
    // or exceed the settlement's actual population at the start of production.
    private static string CatalogCounts(SettlementCompleteState city,IGrouping<string,AvailableConstructionDto> options)
    {
        var list=options.ToArray();
        int flagged=list.Count(x=>HasEngineFlagText(x.FullFailureFlags)||HasEngineFlagText(x.FailureFlags));
        decimal? residents=CityReadings.Population(city);
        var expensive=list.Select(x=>ConstructionDuration.ObservedAmount(x.PopulationInstantExact,x.PopulationInstantCost))
            .Where(cost=>cost>0 && residents>=0 && cost>residents).ToArray();
        var facts=new List<string>();
        if(flagged!=0)facts.Add($"flagged={flagged}");
        if(expensive.Length!=0)
        {
            string price=list.Length==1
                ?$" (requires {CityReadings.Text(expensive[0])}, have {CityReadings.Text(residents)})":"";
            facts.Add($"population short={expensive.Length}"+price);
        }
        return $"{options.Key}={list.Length}"+(facts.Count==0?"":" ["+string.Join(", ",facts)+"]");
    }

    private static string? IndexFaithNotice(EmpireCompleteHumanView v,SettlementCompleteState city) =>
        FaithReading(v,city,true)?.Notice;

    private static (string Notice, decimal Field, decimal Sum, decimal Total)? FaithReading(
        EmpireCompleteHumanView v,SettlementCompleteState city,bool requireDifference)
    {
        if(city is not {Status:"City",SettlementGuid:>0,TileIndex:>=0,MainTerritoryIndex:>=0} ||
           city.LiveMeasures?.ExactYields?.Faith is not decimal field ||
           city.LiveMeasures.SumOfFaithInSettlementExact is not decimal total ||
           ListedDistrictFaith(city) is not decimal sum || requireDifference && field==sum ||
           v.Meta is not {IsAlive:true,WorldSeed:null,EmpireIndex:>=0,EmpireGuid:>0,Turn:>0,WorldWidth:>0,WorldHeight:>0,
               SeatObservationSequence:>0,SandboxFrame:>=0} m || v.UnavailableSections is not {Count:0} ||
           v.Economy?.FixedPointScale is not >0 || v.Map?.HexTilesIncluded!=true ||
           (long)m.WorldWidth*m.WorldHeight>int.MaxValue ||
           city.TileIndex>=(long)m.WorldWidth*m.WorldHeight || city.Column!=city.TileIndex%m.WorldWidth || city.Row!=city.TileIndex/m.WorldWidth ||
           v.Settlements.Count(x=>x?.SettlementGuid==city.SettlementGuid || x?.TileIndex==city.TileIndex ||
               x?.MainTerritoryIndex==city.MainTerritoryIndex || x?.AttachedTerritoryIndices?.Contains(city.MainTerritoryIndex)==true)!=1 ||
           v.Map.ExploredHexTiles?.Where(x=>x?.TileIndex==city.TileIndex || x?.Column==city.Column && x.Row==city.Row)
               .Take(2).ToArray() is not [var cell] || cell.VisibilityState!="LiveVisible" || cell.TileIndex!=city.TileIndex ||
           cell.Column!=city.Column || cell.Row!=city.Row || cell.TerritoryIndex!=city.MainTerritoryIndex ||
           v.Map.ExploredTerritories?.Where(x=>x?.TerritoryIndex==city.MainTerritoryIndex).Take(2).ToArray() is not [var area] ||
           area.OwnerEmpireIndex!=m.EmpireIndex || area.SettlementGuid!=city.SettlementGuid || area.SettlementStatus!="City" ||
           area.SettlementCenterTileIndex!=city.TileIndex || area.Claimed==false || area.IsOwnedByCity==false)return null;
        int scale=v.Economy.FixedPointScale.Value;
        bool Rate(decimal n,float? projected)=>n>=0 && n<int.MaxValue && (float)n==projected &&
            n*scale<int.MaxValue && decimal.Truncate(n*scale)==n*scale && decimal.Round(n,3)==n;
        if(!Rate(field,city.Yields?.Faith) || !Rate(total,city.LiveMeasures.SumOfFaithInSettlement) ||
           city.Districts.Any(d=>d.Column>=m.WorldWidth || d.Row>=m.WorldHeight || (long)d.Row*m.WorldWidth+d.Column!=d.TileIndex ||
               CityReadings.Value(null,d.Yields?.Faith) is not decimal n || !Rate(n,d.Yields?.Faith)))return null;
        return (FormattableString.Invariant($"F{m.SandboxFrame} | Faith/t field={field:G29} | City total={total:G29} | Sum of {city.Districts.Count} shown district rows={sum:G29}. Recheck {city.SettlementGuid}:overview."),field,sum,total);
    }

    // Concurrent player readings only. Keep the three sources and their sample time separate.
    public static string? CurrentFaithChange(EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong id) =>
        CompareFaith(before,after,id,true);

    // Available only to the final, fully bound queue receipt. A simultaneous
    // reading is not a claim that adding to the queue increased faith.
    public static string? QueueFaithAgreement(EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong id) =>
        CompareFaith(before,after,id,false);

    // Reuse the same identity and per-row checks without emitting a queue receipt.
    public static bool FaithFieldChangedWithStableRows(EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong id) =>
        CompareFaith(before,after,id,false)!=null;

    // Recheck the current own city independently. A later agreement is not
    // evidence of equality at the earlier observation.
    public static bool CurrentFaithAgreement(EmpireCompleteHumanView view,SettlementCompleteState city,decimal amount) =>
        VerifiedFaith(view, city, amount, amount, false);
    public static bool CurrentFaithGap(EmpireCompleteHumanView view,SettlementCompleteState city,decimal field,decimal total) =>
        field != total && VerifiedFaith(view, city, field, total, true);

    private static bool VerifiedFaith(EmpireCompleteHumanView view, SettlementCompleteState city, decimal field, decimal total, bool gap) =>
        view?.Meta?.BridgeVersion=="0.6.20" && view.Economy?.FixedPointScale==1000 &&
        FaithReading(view,city,gap) is {} now && now.Field==field && now.Sum==total && now.Total==total &&
        BuyoutFaithIdentity(view,city) &&
        view.Map.ExploredTerritories.Where(t=>t?.TerritoryIndex==city.MainTerritoryIndex).Take(2).ToArray()
            is [{IsOwnedByCity:true,Claimed:true}];

    private static string? CompareFaith(EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong id,bool discrepancy)
    {
        if(id==0 || before?.Meta is not {EmpireGuid:>0,BridgeVersion:"0.6.20"} a || after?.Meta is not {} b ||
           string.IsNullOrWhiteSpace(a.GameId) || string.IsNullOrWhiteSpace(a.LoadId) ||
           a.GameId!=b.GameId || a.LoadId!=b.LoadId || a.EmpireIndex!=b.EmpireIndex || a.EmpireGuid!=b.EmpireGuid ||
           a.Turn!=b.Turn || a.BridgeVersion!=b.BridgeVersion || a.WorldWidth!=b.WorldWidth ||
           a.WorldHeight!=b.WorldHeight || a.WorldWrap!=b.WorldWrap || a.SandboxFrame>=b.SandboxFrame ||
           a.CapturedAtUtc==default || a.CapturedAtUtc>=b.CapturedAtUtc || !(a.SeatObservationSequence<b.SeatObservationSequence) ||
           before.Economy?.FixedPointScale!=1000 || after.Economy?.FixedPointScale!=1000 ||
           before.Settlements?.Where(c=>c?.SettlementGuid==id).Take(2).ToArray() is not [{Districts:{Count:>0 and <=4096} prior} x] ||
           after.Settlements?.Where(c=>c?.SettlementGuid==id).Take(2).ToArray() is not [{Districts:{Count:>0 and <=4096} current} y] ||
           x.TileIndex!=y.TileIndex || x.MainTerritoryIndex!=y.MainTerritoryIndex || prior.Count!=current.Count ||
           FaithReading(after,y,discrepancy) is not {} now || FaithReading(before,x,false) is not {} old ||
           !BuyoutFaithIdentity(before,x) || !BuyoutFaithIdentity(after,y) ||
           (old.Field,old.Sum,old.Total)==(now.Field,now.Sum,now.Total))return null;
        bool Own(EmpireCompleteHumanView v)=>v.Map.ExploredTerritories
            .Where(t=>t?.TerritoryIndex==y.MainTerritoryIndex).Take(2).ToArray() is [{IsOwnedByCity:true,Claimed:true}];
        if(!Own(before) || !Own(after))return null;
        var byTile=prior.ToDictionary(d=>d.TileIndex);
        if(current.Any(d=>!byTile.TryGetValue(d.TileIndex,out var p) || p.DistrictGuid!=d.DistrictGuid ||
            string.IsNullOrWhiteSpace(d.DefinitionName) || d.DefinitionName!=p.DefinitionName))return null;
        if(!discrepancy)
        {
            if(old.Field==old.Sum || old.Sum!=old.Total || old.Total!=now.Total ||
               now.Sum!=now.Total || now.Field!=now.Total ||
               current.Any(d=>d.Yields.Faith!=byTile[d.TileIndex].Yields.Faith))return null;
            return FormattableString.Invariant($"Faith/t field {old.Field:G29} -> {now.Field:G29}. City total and sum of {current.Count} shown district rows both {now.Total:G29} at each reading.");
        }
        string alert=FormattableString.Invariant($"- City {id}, concurrent readings only. {now.Notice}");
        return alert.Length<=180?alert:null;
    }

    // The city list is a selector. Opening one city's catalog is a separate player action.
    public static string SettlementIndex(EmpireCompleteHumanView v)
    {
        var text=new StringBuilder($"## Your settlements | T{v.Meta.Turn} | E{v.Meta.EmpireIndex} | {v.Settlements.Count} records\n");
        OccupationReading.AppendPanel(text,v);
        if (v.Settlements.Count==0)
        {
            text.AppendLine("No current settlement records. Occupied home cities cannot be selected for city orders.");
            return V065RenderFacts.SanitizeWithWarning(text.ToString().TrimEnd());
        }
        text.AppendLine(EmpireNativeBreakdownPanels.FormatSettlementIndexNativePreviewPointer(v));
        string fullGuidance = v.Settlements.Count >= 4
            ? $"Avoid targetId=\"full\" across {v.Settlements.Count} settlements (large paged dump); prefer targeted per-city views (\"<cityId>:overview\", \"<cityId>:queue\", \"<cityId>:infra:compact\")."
            : "targetId=\"full\" opens all details in pages.";
        text.AppendLine($"Use targetId=\"<cityId>:queue\" for the full queue and progress. Choose :sites (existing districts), :damage (damaged or inactive), :actions (costs and cooldowns), :overview, :workforce, :buyout, :infra, :districts, :units or :projects. Use :buyout:item:<definitionName> only for direct prices listed on this city's :buyout pages. Append :compact or :p1 for a build list. {fullGuidance}");
        text.AppendLine("F/I/M/S are per-turn food, industry, money and science. Catalog counts include flagged items. Check placement, costs and population before ordering.");
        text.AppendLine("Faith on each Pop line is the city's FaithNetFromDistricts field. See :overview for the city total and shown district rows.");
        if(CampUpgradeQuote.MenuAdvice(v) is {Length:>0} tip)text.AppendLine(tip);
        string N(decimal? value)=>CityReadings.Text(value);
        var totals=new List<(int Offset,string Detail)>();
        foreach(var city in v.Settlements.OrderBy(c=>c.Status!="City").ThenBy(c=>c.ConstructionQueue.Count!=0).ThenBy(c=>c.SettlementGuid))
        {
            string flags=(city.IsCapital?" | Capital":"")+(city.IsInCrisis==true?" | Crisis":"")+
                (city.ActiveSiege!=null && !IsBridgeV063ZombieSiege(city.ActiveSiege,v)?" | Under siege":"");
            string name=MapIdentity.Name(city.Name,"Settlement");
            text.AppendLine($"### {name} | {city.Status} cityId={city.SettlementGuid} @ ({city.Column},{city.Row}){flags}");
            if (OccupationReading.Captured(city))text.AppendLine(OccupationReading.City(v,city));
            if(city.Status=="Camp" && city.EvolveCityAction?.ActionName=="EvolveToCity")
                text.AppendLine(CampUpgradeQuote.Read(v,city)?.Line()??"Current city upgrade quote unavailable.");
            string present=ResolveCurrentPublicOrderState(city,v), target=ResolveTargetPublicOrderState(city,v);
            text.AppendLine($"Pop={N(CityReadings.Population(city))}/{N(CityReadings.Capacity(city))} | "+
                $"Stability={N(CityReadings.Stability(city))}% ({present}) → target {N(CityReadings.Target(city))}% ({target}) | "+
                $"F/I/M/S={N(CityReadings.Food(city))}/{N(CityReadings.Industry(city))}/{N(CityReadings.Money(city))}/{N(CityReadings.Science(city))}, Influence={InfluenceReading(city) ?? "unknown"}, Faith={N(CityReadings.Faith(city))}");
            text.AppendLine($"NetFood={FoodNet(city,"0.###")}/t | GrowthBox={GrowthBox(city)} | StockDelta={CityReadings.Text(GrowthDelta(city),"+0.###;-0.###;0")}/t");
            if(FaithReading(v,city,false) is {} reading)
            {
                if(reading.Field!=reading.Sum)text.AppendLine(reading.Notice);
                else if(totals.Count<=3 && reading.Total!=reading.Field && Mappable(city))
                {
                    string detail=FormattableString.Invariant($"F{v.Meta.SandboxFrame} City {city.SettlementGuid} district net={reading.Field:G29}/t | City total={reading.Total:G29}/t.");
                    totals.Add((text.Length,detail+Environment.NewLine));
                }
            }
            if (!string.IsNullOrWhiteSpace(city.PublicOrderEffectDefinitionName))
                text.AppendLine($"Public order effect={city.PublicOrderEffectDefinitionName}, Crisis={city.IsInCrisis?.ToString() ?? "Unknown"}");
            text.AppendLine(ConstructionQueueTiming.ProductionStocks(city,v));
            if (city.ConstructionQueue.Count>0)
            {
                var head=city.ConstructionQueue[0];
                var timing=ConstructionQueueTiming.For(head,city,v);
                string blocked=string.IsNullOrWhiteSpace(head.FailureFlags)||head.FailureFlags=="None"?"":" | Blocked "+head.FailureFlags;
                string headLabel=OfficialEnglishLocalization.FormatDefinitionLabel(ResolveQueueLocalizedName(city, head), head.DefinitionName);
                text.AppendLine($"Queue={city.ConstructionQueue.Count} | [0] {headLabel} {timing.Progress}, ~{timing.Duration}t{timing.PooledTag()}{timing.Observation}{blocked}{timing.ParticipationNote(v,city,head)}");
            }
            else if (!ConstructionQueueTiming.Empty(city,v))text.AppendLine("Queue unavailable");
            else text.AppendLine(city.IsAbleToProduce?"Queue empty | Can produce (city production status only)":"Queue empty | "+OccupationReading.FormatProductionUnavailableBrief(v,city));
            var choices=city.AvailableConstructions.Where(x=>x.IsAvailable).GroupBy(x=>x.Category??"Other")
                .OrderBy(g=>g.Key,StringComparer.Ordinal).Select(g=>CatalogCounts(city,g));
            string options=string.Join(", ",choices);
            if (options.Length>0)text.AppendLine("Catalog "+options);
            if (city.ActiveSiege!=null && !IsBridgeV063ZombieSiege(city.ActiveSiege,v))
                text.AppendLine(FormatSiegeLine(city.ActiveSiege,v));
        }
        // Do not create another city page simply to add a supplemental reading.
        if(totals.Count is >0 and <=3 && totals.Sum(p=>p.Detail.Length)<=288 &&
           text.Length<=14000-totals.Sum(p=>p.Detail.Length))
        {
            string original=text.ToString().TrimEnd();
            for(int i=totals.Count-1;i>=0;i--)text.Insert(totals[i].Offset,totals[i].Detail);
            string expanded=V065RenderFacts.SanitizeWithWarning(text.ToString().TrimEnd());
            return expanded.Length<=14000?expanded:V065RenderFacts.SanitizeWithWarning(original);
        }
        return V065RenderFacts.SanitizeWithWarning(text.ToString().TrimEnd());

        bool Mappable(SettlementCompleteState city)=>
            v.Meta.BridgeVersion=="0.6.20" && v.Meta.CapturedAtUtc!=default && v.Economy?.FixedPointScale==1000 &&
            !string.IsNullOrWhiteSpace(v.Meta.GameId) && !string.IsNullOrWhiteSpace(v.Meta.LoadId) &&
            BuyoutFaithIdentity(v,city) && v.Map.ExploredTerritories
               .Where(t=>t?.TerritoryIndex==city.MainTerritoryIndex).Take(2).ToArray() is [{IsOwnedByCity:true,Claimed:true}];
    }
}
