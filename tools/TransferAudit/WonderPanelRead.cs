using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Keep no page, view or free text. This narrow reading covers one own,
    // unfrozen wonder with one contributing city at position zero.
    sealed record WonderFigures(string Identity,string City,int Slot,int Stamp,decimal Paid,decimal Price,decimal Local,decimal Percent);
    sealed record WonderPoint(int T,int Seat,RetiredStamp At,string Digest,string Empire,WonderFigures? Figures);
    readonly Dictionary<string,WonderPoint> wonderPoints=new(StringComparer.OrdinalIgnoreCase);
    HashSet<(int,int)>? wonderSeats;
    static string WonderIdentity(string parent,string part,int x,int y)=>Digest(FormattableString.Invariant($"{parent}|{part}|{x}|{y}"));
    static bool WonderFixed(decimal x)=>x is >=0 and <=2147483.646m && decimal.Truncate(x*1000)==x*1000;

    static WonderFigures? OwnWonderFigures(J view,int seat,int f)
    {
        var m=view.P("Meta");var wp=view.P("WondersAndProjects");
        int w=m.I("WorldWidth"),h=m.I("WorldHeight");
        if(w<=0 || h<=0 || !m.B("IsAlive") || m.P("WorldSeed").Known() || m.S("BridgeVersion")!="0.6.20" ||
           m.I("NumberOfMajorEmpires")!=4 || m.I("EmpireIndex")!=seat || m.I("SandboxFrame")!=f ||
           m.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !PositiveId(m.P("EmpireGuid").Value()) ||
           view.At("Economy.FixedPointScale").D()!=1000 || !HasRows(view,"UnavailableSections") ||
           view.List("UnavailableSections").Any() || !UniqueKeys(wp) ||
           wp.List("EmpireWideConstructions").Where(x=>x.I("EmpireIndex")==seat && x.S("Status")!="Finished")
               .Take(2).ToArray() is not [var p])return null;
        int tile=p.I("TileIndex");
        string parent=p.S("DefinitionName"),part=p.S("ParticipationDefinitionName");
        bool Alias(string key)=>key.Same(parent) || key.Same(part);
        if(!MemoryName(parent) || !MemoryName(part) || parent.Same(part) || tile<0 || tile>=(long)w*h ||
           p.S("Status")!="InConstruction" || !p.B("IsAllocated") || !p.B("ParticipantsObserved") ||
           !p.B("IsArtificialWonder") || !FieldFalse(p,"IsFrozen") || !FieldFalse(p,"VisibleSiteOnly") ||
           p.List("ParticipatingSettlementGuids").ToArray() is not [var id] ||
           id.ValueKind!=JsonValueKind.Number || !PositiveId(id.Value()) ||
           wp.List("EmpireWideConstructions").Count(x=>Alias(x.S("DefinitionName")) ||
               Alias(x.S("ParticipationDefinitionName")) || x.I("TileIndex")==tile)!=1 ||
           !Price39(p,"Cost",out var price) || !Price39(p,"Invested",out var paid) ||
           p.P("InvestedResource").ValueKind!=JsonValueKind.Number || !p.P("InvestedResource").TryGetSingle(out var mirror) ||
           mirror!=(float)paid || !WonderFixed(paid) || !WonderFixed(price) || paid<=0 || paid>=price ||
           p.P("ProductionInvestedRatio").D() is not decimal ratio || ratio is <0 or >1 ||
           wp.List("ArtificialWonders").Where(x=>Alias(x.S("DefinitionName")) || Alias(x.S("ParticipationDefinitionName")))
               .Take(2).ToArray() is not [var card] || card.S("DefinitionName")!=parent ||
           card.S("ParticipationDefinitionName")!=part || !card.B("IsInConstruction") || !card.B("IsClaimedByViewer") ||
           !FieldFalse(card,"IsBuilt") || card.I("ClaimerEmpireIndex")!=seat || card.I("ClaimedByEmpireIndex")!=seat ||
           card.P("CurrentEmpireIndex").Known() && card.I("CurrentEmpireIndex")!=seat ||
           card.I("BuiltTileIndex")!=tile || card.I("Column")!=tile%w || card.I("Row")!=tile/w ||
           card.P("IsFrozen").Known() && !FieldFalse(card,"IsFrozen") || card.P("EngineProductionCostExact").D()!=price)return null;
        var towns=view.List("Settlements").ToArray();
        if(towns.Where(c=>c.P("SettlementGuid").Value()==id.Value()).Take(2).ToArray() is not [var city] ||
           city.S("Status")!="City" || city.P("CurrentProductionInvested").D()!=paid ||
           towns.SelectMany(c=>c.List("ConstructionQueue")).Count(r=>Alias(r.S("DefinitionName")))!=1)return null;
        var queue=city.List("ConstructionQueue").ToArray();
        if(queue.Length==0 || queue.Length!=city.I("ObservedConstructionQueueLength") ||
           !UniquePositive(queue.Select(r=>r.P("ConstructionId").Value()).ToArray()) ||
           queue.Where((r,i)=>r.I("QueueIndex")!=i).Any())return null;
        var q=queue[0];var ui=q.P("Presentation");int stamp=ui.I("ConstructionQueueFrame");
        if(q.S("Category")!="EmpireWideConstructionParticipation" || q.S("DefinitionName")!=part ||
           q.P("TargetTileIndex").D()!=-1 || !Price39(q,"ProductionCost",out var cost) || cost!=price ||
           !Price39(q,"InvestedProduction",out var total) || total!=paid ||
           stamp is <0 or int.MaxValue || stamp>(long)f+1 || ui.P("ProductionCostExact").ValueKind!=JsonValueKind.Null ||
           ui.P("ProductionInvestedExact").D()!=0)return null;
        return new(WonderIdentity(parent,part,tile%w,tile/w),id.Value(),0,stamp,paid,price,0,ratio*100m);
    }

    // ReadView verified the digest and scope before this hook. Its timing and
    // score bookkeeping are already complete. Never open another file here.
    void RememberWonderPoint(J view,string hash,int t,int e,int f)
    {
        wonderSeats??=tools.Where(WonderTab).Select(x=>(x.I("Turn"),x.I("EmpireIndex"))).ToHashSet();
        if(!wonderSeats.Contains((t,e)) || wonderPoints.ContainsKey(hash))return;
        var m=view.P("Meta");
        if(t<1 || e is <0 or >3 || m.S("GameId")!=game || m.S("LoadId")!=load || m.I("Turn")!=t ||
           m.I("EmpireIndex")!=e || CivicPanelClock(m,"") is not {} stamp || stamp.Frame!=f)return;
        wonderPoints.Add(hash,new(t,e,stamp,hash,m.P("EmpireGuid").Value(),OwnWonderFigures(view,e,f)));
    }

    // An exact same-view independent comparison. No ReferenceAt call, no
    // additional timing sample and no transfer of a queue stamp to another view.
    ProjectViewKey? WonderSource(WonderPoint p)
    {
        if(p.Figures is not {} a || !directByView.TryGetValue(p.Digest,out var proof) ||
           !projectionByView.TryGetValue(p.Digest,out var owner) || !owner.P("Simulation").Equals(proof.Actual) ||
           owner.I("Seat")!=p.Seat || proof.Viewer!=p.Seat || proof.Turn!=p.T || proof.Frame!=p.At.Frame ||
           proof.Scale!=1000 || !revisions.TryGetValue((p.T,p.At.Frame),out var samples))return null;
        int rev=RevisionFor(samples,p.At.Time);
        var fields=projectViewCells.Where(x=>x.View.ViewSha256.Same(p.Digest) && x.City==a.City && x.Slot==0).ToArray();
        if(rev<0 || !samples[rev].Equals(proof.Snapshot) || fields.Length!=2 ||
           fields.Where(x=>x.Field=="Invested").ToArray() is not [var amount] ||
           fields.Where(x=>x.Field=="Cost").ToArray() is not [var cost] || amount.View!=cost.View ||
           amount.Head is not {} h || !PositiveId(h.ConstructionId) || h.QueueUpdated!=a.Stamp ||
           h.LocalParticipation!="0" || h.NativeProjectTotal!=Number(a.Paid) || h.CurrentProductionInvested!=Number(a.Paid) ||
           AmountScope(amount.Reading)!="DistinctLevelsVerified" || amount.Reading.Ui!="0" ||
           amount.Reading.Local!="0" || amount.Reading.Projection!="0" || cost.Reading.Parent!=amount.Reading.Parent ||
           AmountScope(cost.Reading)!="ProjectOnlyNoLocalReading" || cost.Reading.Simulation!=Number(a.Price) ||
           cost.Reading.Sources is not {Projection:"MaxSentinel",City:"MaxSentinel",Presentation:"Null"})return null;
        var k=amount.View;
        return k.Turn==p.T && k.Seat==p.Seat && k.Frame==p.At.Frame && k.Observation==p.At.Observation &&
            k.CaptureClockSha256==Digest(p.At.Time.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture)) &&
            k.Revision==rev && k.SimulationSha256==proof.NativeSha256 &&
            PublishedAt(k.SimulationFrame,k.Frame) && !ambiguousQueueKeys.Contains((p.T,p.Seat,k.Observation)) &&
            !projectViewCells.Any(c=>c.View.Turn==p.T && c.View.Seat==p.Seat &&
                c.View.Observation==k.Observation && c.View!=k) ? k : null;
    }
}
