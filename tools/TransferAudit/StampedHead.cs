using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Additional single-view diagnosis only. QueueUpdated is the queue's last change,
    // not the sample time. Keep the signed local amount and pooled progress separate.
    sealed record StampedHead(string ConstructionId,int QueueUpdated,string LocalParticipation,
        string CurrentProductionInvested,string NativeProjectTotal);

    static StampedHead? ReadStampedHead(ProjectViewKey? key,J raw,J view,int scale,string city,
        int slot,string field,ProjectAmount fact)
    {
        // ProjectViewSource has already bound this observation to its own sampled
        // seat, as-of revision, exact view and published F+1 simulation.
        if(key==null || slot!=0 || field!="Invested" || scale<=0 || !PositiveId(city) ||
           AmountScope(fact)!="DistinctLevelsVerified" || !MemoryName(fact.Parent))return null;
        var sim=raw.P("Simulation");var meta=view.P("Meta");
        if(!raw.B("IsAlive") || sim.I("EconomicReadback")!=1 || sim.I("ProjectReadback")!=1 || sim.I("Seat")!=key.Seat ||
           raw.I("Seat")!=key.Seat || meta.I("EmpireIndex")!=key.Seat ||
           sim.I("Frame")!=key.SimulationFrame || !PublishedAt(key.SimulationFrame,key.Frame) ||
           meta.I("SandboxFrame")!=key.Frame || meta.I("Turn")!=key.Turn ||
           meta.P("SeatObservationSequence").D()!=key.Observation || view.At("Economy.FixedPointScale").D()!=scale ||
           view.List("Settlements").Where(c=>c.P("SettlementGuid").Value()==city).Take(2).ToArray() is not [var town] ||
           raw.List("OwnSites").Where(c=>c.P("Id").Value()==city).Take(2).ToArray() is not [var projected] ||
           sim.List("Settlements").Where(c=>c.P("Id").Value()==city).Take(2).ToArray() is not [var native] ||
           town.S("Status")!="City" || native.S("Status")!="City" || projected.S("Status")!="City")return null;
        var q=native.P("Construction");
        var source=projected.List("Constructions").ToArray();
        var rows=town.List("ConstructionQueue").ToArray();
        var items=q.List("Items").ToArray();
        int stamp=q.I("Updated");
        if(rows.Length==0 || source.Length!=rows.Length || items.Length!=rows.Length ||
           q.I("Count")!=items.Length || town.I("ObservedConstructionQueueLength")!=rows.Length ||
           stamp is <0 or int.MaxValue || stamp>key.SimulationFrame ||
           !BoundQueueItems(source,rows,false).All(x=>x) ||
           !UniquePositive(items.Select(x=>x.P("Id").Value())) || !UniqueKeys(q))return null;
        for(int i=0;i<rows.Length;i++){
            var r=rows[i];var item=items[i];var ui=r.P("Presentation");
            if(!UniqueKeys(r) || !UniqueKeys(source[i]) || item.P("Id").ValueKind!=JsonValueKind.Number ||
               item.P("Id").Value()!=r.P("ConstructionId").Value() || item.S("Definition")!=r.S("DefinitionName") ||
               item.P("Shared").ValueKind!=(r.S("Category")=="EmpireWideConstructionParticipation"?JsonValueKind.True:JsonValueKind.False) ||
               !ExactQueueSite(item,r,meta.I("WorldWidth"),meta.I("WorldHeight")) ||
               ui.I("ConstructionQueueFrame")!=stamp)return null;
        }
        // A same-named production offer has no construction ID or queue update and
        // is never consulted, even if its displayed price happens to agree.
        var head=rows[0];string token=head.S("DefinitionName");
        bool Alias(string name)=>name.Equals(token,StringComparison.OrdinalIgnoreCase) ||
            name.Equals(fact.Parent,StringComparison.OrdinalIgnoreCase);
        if(!MemoryName(token) || token.Equals(fact.Parent,StringComparison.OrdinalIgnoreCase) ||
           head.S("Category")!="EmpireWideConstructionParticipation" || rows.Count(x=>Alias(x.S("DefinitionName")))!=1 ||
           view.P("WondersAndProjects").List("EmpireWideConstructions").Where(x=>x.I("EmpireIndex")==key.Seat &&
               x.S("Status") is "InConstruction" or "Freezed" &&
               (Alias(x.S("ParticipationDefinitionName")) || Alias(x.S("DefinitionName")))).Take(2).ToArray() is not [var pool] ||
           pool.S("DefinitionName")!=fact.Parent || pool.S("ParticipationDefinitionName")!=token ||
           pool.P("VisibleSiteOnly").ValueKind!=JsonValueKind.False || !UniqueKeys(pool) ||
           sim.List("Projects").Where(x=>Alias(x.At("Observed.Participation").Value()) ||
               Alias(x.At("Observed.Project").Value())).Take(2).ToArray() is not [var parent] ||
           !UniqueKeys(parent))return null;
        if(NativeDecimal(items[0].P("Invested"),scale) is not decimal local || local<0 ||
           NativeDecimal(source[0].P("Invested"),scale)!=local ||
           head.At("Presentation.ProductionInvestedExact").D()!=local ||
           NativeDecimal(parent.At("Observed.Invested"),scale) is not decimal total || total<0 || local==total ||
           town.P("CurrentProductionInvested").D()!=total || head.P("InvestedProductionExact").D()!=total ||
           pool.P("InvestedExact").D()!=total || Number(local)!=fact.Local || Number(total)!=fact.Simulation)return null;
        return new(head.P("ConstructionId").Value(),stamp,Number(local),Number(total),fact.Simulation);
    }
}
