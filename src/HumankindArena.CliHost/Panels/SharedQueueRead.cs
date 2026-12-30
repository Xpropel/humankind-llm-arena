using HumankindArena.Contracts;
using System.Globalization;

namespace HumankindArena.CliHost;

// This is a read-only cross-check inside one player view. A queue stamp belongs
// to the city queue, not to the parent's progress or to a second observation.
internal static class SharedQueueRead
{
    private static bool Same(string? a,string? b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    internal static bool SingleParent(EmpireCompleteHumanView v,EmpireWideConstructionDto p) =>
        p is {IsAllocated:true,VisibleSiteOnly:false,Status:"InConstruction" or "Freezed",TileIndex:>=0} &&
        p.EmpireIndex==v.Meta.EmpireIndex && p.TileIndex<(long)v.Meta.WorldWidth*v.Meta.WorldHeight &&
        v.Meta.WorldWidth>0 && v.Meta.WorldHeight>0 && !string.IsNullOrWhiteSpace(p.DefinitionName) &&
        v.WondersAndProjects.EmpireWideConstructions.Count(x=>x!=null && x.EmpireIndex==p.EmpireIndex &&
            (Same(x.DefinitionName,p.DefinitionName) || x.TileIndex==p.TileIndex ||
             !string.IsNullOrEmpty(p.ParticipationDefinitionName) &&
             (Same(x.DefinitionName,p.ParticipationDefinitionName) || Same(x.ParticipationDefinitionName,p.ParticipationDefinitionName))))==1;

    private static bool Exact(decimal? x)=>x is decimal n && n>=0m && n<=(int.MaxValue-1m)/1000m &&
        n*1000m==decimal.Truncate(n*1000m);

    // The opening already binds the city, exact contribution row and parent via
    // ParticipationScope. A UI gain belongs to that stamped presentation. It is
    // neither cumulative city investment nor proof of a transfer to the parent.
    internal static (string City,string Project)? OpeningRates(EmpireCompleteHumanView view,
        SettlementCompleteState city,QueuedConstructionDto row,ConstructionQueueTiming t,int available)
    {
        if(view.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,EmpireGuid:>0,Turn:>0,WorldSeed:null,
                SandboxFrame:>=0,SeatObservationSequence:>0} m || view.Economy?.FixedPointScale!=1000 ||
            m.CapturedAtUtc==default || m.CapturedAtUtc.Offset!=TimeSpan.Zero ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            view.UnavailableSections is not {Count:0} || m.EmpireIndex<0 || m.EmpireIndex>=m.NumberOfMajorEmpires ||
            row.QueueIndex!=0 || !ReferenceEquals(city.ConstructionQueue?.FirstOrDefault(),row) ||
            t is not {IsShared:true,ProjectTimer:true,ProjectRate:true,UsesPool:true,Blocked:false,
                Besieged:false,UnconfirmedFunding:false,Turns:>0,ActiveCities:1 or 2} ||
            EnginePanelInspector.FindOwnActiveSharedProject(view,row.DefinitionName) is not
                {IsArtificialWonder:true,IsFrozen:false,Status:"InConstruction",FailureFlags:"None",
                 PresentationFailureFlags:"None",ParticipantsObserved:true,ParticipatingSettlementGuids:{} ids,
                 CostExact:decimal price,InvestedExact:decimal done,ProductionGainPerTurnExact:decimal rate} p ||
            !SingleParent(view,p) || ids.Count!=t.ActiveCities || !ids.Contains(city.SettlementGuid) ||
            ids.Distinct().Count()!=ids.Count || p.ParticipationDefinitionName!=row.DefinitionName ||
            p.RawProductionTimer!=t.Turns || p.RemainingTurns!=t.Turns || p.NumberOfRemainingProductionTurns!=t.Turns ||
            t.Cost!=price || t.Invested!=done || t.Rate!=rate || price<=done || done<=0 || rate<=0 ||
            !Exact(price) || !Exact(done) || !Exact(rate) || p.Cost!=(float)price || p.Invested!=(float)done ||
            p.InvestedResource!=(float)done || p.ProductionGainPerTurn!=(float)rate)return null;

        bool separate=false;
        string? local=null;
        foreach(var id in ids)
        {
            if(id==0 || view.Settlements.Where(x=>x?.SettlementGuid==id).Take(2).ToArray() is not [var c] ||
                c is not {Status:"City",IsAbleToProduce:true,CurrentProductionStock:0,
                    LiveMeasures.ExactYields.Industry:decimal cityRate,ConstructionQueue:[var head,..]} ||
                cityRate<=0 || !Exact(cityRate) || c.Yields?.Industry!=(float)cityRate ||
                ConstructionQueueTiming.ExactCityRate(c)!=cityRate || c.CurrentProductionInvested!=done ||
                c.ObservedConstructionQueueLength!=c.ConstructionQueue.Count ||
                c.ConstructionQueue.Count(q=>Same(q?.DefinitionName,p.ParticipationDefinitionName))!=1 ||
                head is not {Category:"EmpireWideConstructionParticipation",QueueIndex:0,ConstructionId:>0,
                    TargetTileIndex:-1,FailureFlags:"None",Presentation:{ConstructionQueueFrame:int stamp,
                        ProductionInvestedExact:0m,ProductionCostExact:null,ProductionGainExact:decimal step,
                        FailureFlags:"None",Frozen:false}} ||
                stamp<0 || stamp>m.SandboxFrame || stamp==int.MaxValue || step<=0 || !Exact(step) ||
                head.Presentation.ProductionGain!=(float)step || head.DefinitionName!=p.ParticipationDefinitionName ||
                head.InvestedProductionExact!=done || head.InvestedProduction!=(float)done ||
                head.ProductionCostExact!=price || head.ProductionCost!=(float)price)return null;
            separate|=step!=cityRate || ids.Count==1 && cityRate!=rate;
            if(ReferenceEquals(city,c))
                local=FormattableString.Invariant($" [F{m.SandboxFrame} city {cityRate:G29}/t, UI step {step:G29} q stamp {stamp}]");
        }
        if(!separate || local==null)return null;
        string project=FormattableString.Invariant($" (project {rate:G29}/t)");
        if(local.Length+project.Length>available)return null;
        return (local,project);
    }

    // A null selector is the explicit wonders panel. Do not partially
    // enumerate a large or incomplete roster as if it were the entire project.
    internal static string Detail(EmpireCompleteHumanView v,EmpireWideConstructionDto p,
        SettlementCompleteState? selected=null,bool compact=true)
    {
        string recheck=selected==null?"":FormattableString.Invariant(
            $"- Local queue reading unconfirmed. Check view_panel(tab=\"cities\",targetId=\"{selected.SettlementGuid}:queue\").");
        if(v.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,WorldSeed:null,Turn:>0,EmpireIndex:>=0,
                EmpireGuid:>0,SandboxFrame:>=0,SeatObservationSequence:>0} m || m.EmpireIndex>=m.NumberOfMajorEmpires ||
            m.CapturedAtUtc==default || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections is not {Count:0} || v.Economy?.FixedPointScale!=1000 ||
            p is not {IsArtificialWonder:true,ParticipantsObserved:true,ParticipatingSettlementGuids:{} members} ||
            p.IsFrozen!=(p.Status=="Freezed") || !SingleParent(v,p) || !Exact(p.InvestedExact) || !Exact(p.CostExact) ||
            p.CostExact<=0 || p.InvestedExact>p.CostExact || p.Cost!=(float?)p.CostExact ||
            p.Invested!=(float?)p.InvestedExact || p.InvestedResource!=(float?)p.InvestedExact ||
            p.ParticipationDefinitionName is not {Length:>0 and <=180} name || Same(name,p.DefinitionName) ||
            !name.All(ch=>char.IsAsciiLetterOrDigit(ch) || ch=='_') ||
            v.WondersAndProjects.ArtificialWonders?.Where(w=>w!=null && (Same(w.DefinitionName,p.DefinitionName) ||
                Same(w.ParticipationDefinitionName,name))).Take(2).ToArray() is not
                [{IsInConstruction:true,IsClaimedByViewer:true,IsBuilt:false} card] ||
            card.DefinitionName!=p.DefinitionName || card.ParticipationDefinitionName!=name ||
            card.ClaimerEmpireIndex!=m.EmpireIndex || card.ClaimedByEmpireIndex!=m.EmpireIndex ||
            card.CurrentEmpireIndex is int owner && owner!=m.EmpireIndex || card.BuiltTileIndex!=p.TileIndex ||
            card.Column!=p.TileIndex%m.WorldWidth || card.Row!=p.TileIndex/m.WorldWidth ||
            card.IsFrozen.HasValue && card.IsFrozen!=p.IsFrozen ||
            card.EngineProductionCostExact.HasValue && card.EngineProductionCostExact!=p.CostExact ||
            selected!=null && (selected.Status!="City" || selected.SettlementGuid==0 ||
                v.Settlements?.Count(c=>c?.SettlementGuid==selected.SettlementGuid)!=1) ||
            selected==null && (members.Count is 0 or >4) || SharedProjectFunding.Read(v,p).Count<0)
            return recheck;

        if(selected!=null && !members.Contains(selected.SettlementGuid))
        {
            bool cardListed=selected.IsAbleToProduce &&
                selected.AvailableConstructions?.Where(c=>Same(c?.DefinitionName,name)).Take(2).ToArray()
                is [{IsAvailable:true,IsSharedParticipation:true,IsPositionable:false,DefinitionName:var token,
                    Category:"EmpireWideConstructionParticipation",ProviderEmpireIndex:-1,FailureFlags:"None"}] && token==name;
            return cardListed
                ? FormattableString.Invariant($"- Check participation in map_city(cityId=\"{selected.SettlementGuid}\",previewItem=\"{name}\",compact=true).")
                : FormattableString.Invariant($"- Check view_panel(tab=\"cities\",targetId=\"{selected.SettlementGuid}:catalog\") before joining.");
        }
        if(selected!=null && !compact)return ""; // the full queue already contains its own readings

        var local=new List<string>();
        foreach(ulong id in members)
        {
            if(selected!=null && selected.SettlementGuid!=id)continue;
            if(v.Settlements?.Where(c=>c?.SettlementGuid==id).Take(2).ToArray() is not [var city] ||
                selected!=null && !ReferenceEquals(city,selected) ||
                city.ConstructionQueue?.Where(q=>Same(q?.DefinitionName,name)).Take(2).ToArray() is not
                    [{Category:"EmpireWideConstructionParticipation",TargetTileIndex:-1,ConstructionId:>0} row] ||
                row.DefinitionName!=name || row.InvestedProductionExact!=p.InvestedExact ||
                row.ProductionCostExact!=p.CostExact || row.QueueIndex==0 && city.CurrentProductionInvested!=p.InvestedExact ||
                !ConstructionQueueTiming.CurrentSharedUi(v,row) || row.Presentation is not {ConstructionQueueFrame:int stamp} ui ||
                !Exact(ui.ProductionInvestedExact) || ui.ProductionCostExact!=null && !Exact(ui.ProductionCostExact))
                return recheck;
            string cost=ui.ProductionCostExact?.ToString("G29",CultureInfo.InvariantCulture)??"?";
            local.Add(FormattableString.Invariant($"cityId={id} slot={row.QueueIndex} {ui.ProductionInvestedExact:G29}/{cost} q={stamp}"));
        }
        if(local.Count==0)return recheck;
        string text=FormattableString.Invariant($"T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame} O{m.SeatObservationSequence}. ")+
            "Project total counts once. Local UI invested/cost (Ind, ? unknown, q queue stamp) · "+
            string.Join(", ",local)+". Cumulative city contributions unknown.";
        return text.Length<=317 ? (selected==null?" | ":"- ")+text : recheck;
    }
}
