using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // No timed-status readback exists in Simulation. Keep the previous target
    // verdict. Each value is an observation, not an attribution to an event.
    sealed record ProcessionSide(int Frame,int Observation,int Revision,decimal Treasury,decimal Influence,
        decimal StabilityTarget,decimal Population,decimal CityMoney,FaithReading Faith);
    sealed record ProcessionObservation(string City,ProcessionSide Before,ProcessionSide After,
        int ViewerDuration,string FirstLine,int Receiver,bool NativeStatusObserved=false,bool DiagnosticOnly=true)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public ClosedProcessionStamp? Closing {get;init;}
    }
    sealed record ProcessionPair(string City,string Name,ProcessionSide Before,ProcessionSide After,int Duration,J Old,J Current);

    ProcessionObservation? ProcessionReadings(ActionWitness w,J order,J tool,int receiver,TargetAssessment result)
    {
        if(result.State!="OutsideScope" || result.Evidence!="NoDirectRule" || result.Pre is not {} p || result.Post is not {} q ||
           !directByView.TryGetValue(p,out var a) || !directByView.TryGetValue(q,out var b) ||
           !revisions.TryGetValue((w.T,a.Frame),out var left) || !revisions.TryGetValue((w.T,b.Frame),out var right))return null;
        return ReadProcession(w,order,tool,receiver,result,a,b,left,right);
    }

    // Endpoint evidence is shared. Receipt requirements remain in each caller.
    static ProcessionPair? ProcessionEndpoints(ActionWitness w,J order,J tool,TargetAssessment result,
        SimulationWitness a,SimulationWitness b,IReadOnlyList<J> left,IReadOnlyList<J> right)
    {
        const string effect="Status_Settlement_Procession";
        var id=w.Args.S("cityId");var x=w.Before.P("Meta");var y=w.After.P("Meta");
        if(w.Kind!="settlement_procession" || w.Order!="OrderSettlementStartProcession" ||
           !OwnSingleActionBound(w,order,tool,0,1,"city_admin") ||
           !DraftCancellationClock(tool,w.Before,w.After) || !SuccessfulOrder(order) || !SuccessfulOrder(w.Primary) ||
           w.Primary.S("ActionId")!=tool.S("ToolCallId") || w.Primary.S("OrderType")!=w.Order || w.Primary.S("ActionType")!=w.Kind ||
           w.Args.S("op")!="procession" || !PositiveId(id) || !UniqueKeys(w.Args) || w.Args.EnumerateObject().Count()!=2 ||
           w.Parameters.S("settlementGuid")!=id || w.Parameters.EnumerateObject().Count()!=1 ||
           !WitnessPair(a,b,w.T,w.Seat,x.I("SandboxFrame"),w.Frame) || w.Frame!=y.I("SandboxFrame") ||
           result.State!="OutsideScope" || result.Evidence!="NoDirectRule" ||
           result.Pre is not {Length:64} || result.Post is not {Length:64} || result.Pre.Same(result.Post) ||
           result.NativeBefore!=a.NativeSha256 || result.NativeAfter!=b.NativeSha256 ||
           x.S("BridgeVersion")!="0.6.20" || y.S("BridgeVersion")!=x.S("BridgeVersion") ||
           !PositiveId(x.P("EmpireGuid").Value()) || x.P("EmpireGuid").Value()!=y.P("EmpireGuid").Value() ||
           x.S("GameId")!=y.S("GameId") || x.S("LoadId")!=y.S("LoadId") ||
           a.Snapshot.S("Token")=="" || a.Snapshot.S("Token")!=b.Snapshot.S("Token") ||
           a.Snapshot.I("Process")<1 || a.Snapshot.I("Process")!=b.Snapshot.I("Process") ||
           Stamp(b.Snapshot,"BeganUtc") is not {} began || Stamp(x,"CapturedAtUtc") is not {} previous || began<=previous)return null;

        ProcessionSide? Read(SimulationWitness s,IReadOnlyList<J> series,J v,out J city)
        {
            city=default;
            var m=v.P("Meta");int index=RevisionFor(series,Stamp(m,"CapturedAtUtc"));
            if(index<0 || index!=s.Snapshot.I("Revision") || !s.Snapshot.Equals(series[index]) ||
               m.I("WorldWidth")!=s.Width || m.I("WorldHeight")!=s.Height ||
               s.Snapshot.List("Seats").Where(z=>z.I("Seat")==w.Seat).Take(2).ToArray() is not [var one] ||
               one.P("Simulation") is not {ValueKind:JsonValueKind.Object} sim ||
               Digest(sim.GetRawText())!=s.NativeSha256 || Digest(s.Actual.GetRawText())!=s.NativeSha256 ||
               ThreeFaithMeters(s.Snapshot,v,w.T,w.Seat,s.Frame,s.Scale,id) is not {Field:>=0,Districts:>=0,Total:>=0,Rows:>0} faith ||
               v.List("Settlements").Where(t=>t.P("SettlementGuid").Value()==id).Take(2).ToArray() is not [var home])return null;
            int tile=home.I("TileIndex"),land=home.I("MainTerritoryIndex");
            var map=v.P("Map");var native=Identified(sim,"Settlements",id);var stats=home.At("LiveMeasures.ExactYields");
            if(land<0 || !map.B("HexTilesIncluded") || !HasRows(home,"ActiveStatuses") ||
               v.List("Settlements").Count(t=>t.I("TileIndex")==tile || t.I("MainTerritoryIndex")==land)!=1 ||
               map.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile).Take(2).ToArray() is not [var cell] ||
               cell.S("VisibilityState")!="LiveVisible" || !ExactSite(cell,home,s.Width,s.Height) || cell.I("TerritoryIndex")!=land ||
               map.List("ExploredTerritories").Where(t=>t.I("TerritoryIndex")==land).Take(2).ToArray() is not [var area] ||
               area.I("OwnerEmpireIndex")!=w.Seat || area.P("SettlementGuid").Value()!=id || area.S("SettlementStatus")!="City" ||
               area.I("SettlementCenterTileIndex")!=tile || area.P("IsOwnedByCity").ValueKind==JsonValueKind.False ||
               area.P("Claimed").ValueKind==JsonValueKind.False ||
               home.List("Districts").Any(d=>d.At("Yields.Faith").D() is not >=0) ||
               native.I("Updated")<0 || native.I("Updated")>sim.I("Frame") ||
               NativeDecimal(sim.At("Balances.Money"),s.Scale) is not decimal money || money!=v.At("Economy.MoneyStockExact").D() ||
               NativeDecimal(sim.At("Balances.Influence"),s.Scale) is not decimal influence || influence!=v.At("Economy.InfluenceStockExact").D() ||
               NativeDecimal(native.At("Output.StabilityTarget"),s.Scale) is not decimal target || target!=stats.P("StabilityTarget").D() ||
               NativeDecimal(native.At("Output.Population"),s.Scale) is not decimal pop || pop!=stats.P("Population").D() ||
               NativeDecimal(native.At("Output.Money"),s.Scale) is not decimal rate || rate!=stats.P("Money").D())return null;
            city=home;
            return new(s.Frame,m.I("SeatObservationSequence"),index,money,influence,target,pop,rate,faith);
        }

        if(Read(a,left,w.Before,out var old) is not {} prior || Read(b,right,w.After,out var next) is not {} now ||
           old.I("TileIndex")!=next.I("TileIndex") || old.I("MainTerritoryIndex")!=next.I("MainTerritoryIndex") ||
           old.S("Name")!=next.S("Name") || next.S("Name") is not {Length:>0 and <=64} name || name.Trim()!=name ||
           name.Any(ch=>!char.IsLetter(ch) && ch is not ('\'' or '’' or '-' or ' ')) ||
           prior.Influence!=now.Influence || prior.Population!=now.Population || prior.CityMoney!=now.CityMoney ||
           prior.Faith.Rows!=now.Faith.Rows ||
           old.List("ActiveStatuses").Any(z=>z.S("DefinitionName")==effect) ||
           next.List("ActiveStatuses").Where(z=>z.S("DefinitionName")==effect).Take(2).ToArray() is not [var status] ||
           status.S("State")!="Running" || status.I("TurnWhenApplied")!=w.T)return null;
        static (string Id,int Tile) Row(J d)=>(d.P("DistrictGuid").Value(),d.I("TileIndex"));
        if(!old.List("Districts").Select(Row).Order().SequenceEqual(next.List("Districts").Select(Row).Order()))return null;
        int duration=status.I("RemainingTurns");var offer=old.P("ProcessionAction");var used=next.P("ProcessionAction");
        if(duration<1 || duration!=status.I("InitialDuration") || offer.P("MoneyCostExact").D() is not decimal price ||
           price<=0 || prior.Treasury-now.Treasury!=price || !offer.B("IsAvailable") || offer.S("FailureFlags")!="None" ||
           used.P("IsAvailable").ValueKind!=JsonValueKind.False || used.S("FailureFlags")!="ActionNotReady" ||
           offer.P("RemainingCooldown").Known() && offer.I("RemainingCooldown")!=0 ||
           used.I("RemainingCooldown")<1 || used.I("RemainingCooldown")!=used.I("CooldownDuration") ||
           new[]{offer,used}.Any(t=>t.S("ActionName")!="Procession" || t.S("StatusDefinitionName")!=effect ||
             t.P("EffectIsPermanent").ValueKind!=JsonValueKind.False || t.I("EffectDurationTurns")!=duration ||
             t.P("MoneyCostExact").D()!=price || t.P("PopulationCostExact").D()!=0 || t.P("InfluenceCostExact").D()!=0))return null;
        return new(id,name,prior,now,duration,old,next);
    }

    static ProcessionObservation? ReadProcession(ActionWitness w,J order,J tool,int receiver,TargetAssessment result,
        SimulationWitness a,SimulationWitness b,IReadOnlyList<J> left,IReadOnlyList<J> right)
    {
        if(w.Delivery!=null || receiver<=tool.I("ProviderCallSequence") || VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body ||
           ProcessionEndpoints(w,order,tool,result,a,b,left,right) is not {} pair ||
           pair.After.Faith.Total==pair.Before.Faith.Total)return null;
        const string effect="Status_Settlement_Procession";
        var (id,name,prior,now,duration,old,next)=pair;

        if(prior.Faith.Field!=now.Faith.Field || now.Faith.Districts==now.Faith.Field)
            return SynchronizedProcession(w,order,tool,receiver,id,name,prior,now,duration,old,next);
        // Verify only the order's signed first line. The rest belongs to session notices.
        string start=$"procession executed in **{name}** (`cityId={id}`) at T{w.T}. GainedStatus=[`{effect}` ({duration}/{duration}t)], "+
            $"Money=`{Number(prior.Treasury)} -> {Number(now.Treasury)}`, Stability target=`{Number(prior.StabilityTarget)}% -> {Number(now.StabilityTarget)}%`.";
        var u=prior.Faith;var v=now.Faith;
        string detail=$" Own cityId={id} F{a.Frame} -> F{b.Frame} | Faith/t, city total {Number(u.Total)} -> {Number(v.Total)}, "+
            $"{v.Rows} shown district rows {Number(u.Districts)} -> {Number(v.Districts)}, city district field {Number(u.Field)} -> {Number(v.Field)}."+
            $" The field and rows differ. Recheck view_panel(tab=\"cities\",targetId=\"{id}:overview\").";
        var first=w.Primary.S("VerificationMessage");
        if(first!=order.S("VerificationMessage") || first!=start && first!=start+detail ||
           w.Body.Split('\n',2)[0]!="SUCCESS: "+first || w.Body.Contains('\r') ||
           w.Body.Split("Faith/t, city total").Length!=(first==start?1:2))return null;
        return new(id,prior,now,duration,first==start?"StatusMoneyAndStability":"AlsoThreeFaithReadings",receiver);
    }
}
