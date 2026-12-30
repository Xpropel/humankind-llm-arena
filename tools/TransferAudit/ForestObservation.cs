using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // The raw regional reserve is an optional, independent balance, not an
    // allocation ledger for this order. Two forests may belong to one city.
    sealed record ForestReserve(string City,int Center,int MainRegion,decimal Before,decimal After);
    sealed record ForestObservation(string Army,int Origin,int Tile,string MapMarker,string StandingTerrain,
        int Territory,decimal WorkStock,decimal WorkGauge,int EstimatedTurns,decimal ListedProductionGain,
        decimal ListedSiegePointNet,decimal ListedPollutionGain,ForestReserve? RegionReserve,string ReceiptDetail)
    {
        public string WorkSource=>"PlayerOwnCondition";
        public string NativeEvidence=>"ArmyPositionStateMembersMPAndStandingTerrain";
        public string CompletionAndPayout=>"NotEstablished";
    }
    static ForestReserve? ForestCity(ActionWitness w,SimulationWitness a,SimulationWitness b,int region)
    {
        (string Id,int Tile,int Main,decimal Stock)? Read(J v,SimulationWitness s){
            if(s.Actual.I("EconomicReadback")!=1 || s.Actual.I("RegionReadback")!=1 ||
               v.P("Map").List("ExploredTerritories").Where(x=>x.I("TerritoryIndex")==region).Take(2).ToArray() is not [var area] ||
               !UniqueKeys(area) || area.I("OwnerEmpireIndex")!=w.Seat || !area.B("IsOwnedByCity") ||
               area.S("SettlementStatus")!="City")return null;
            string city=JoinedNumber(area.P("SettlementGuid"));
            var ui=JoinedOne(v,"Settlements","SettlementGuid",city);var raw=Identified(s.Actual,"Settlements",city);
            if(city=="" || ui.S("Status")!="City" || raw.S("Status")!="City" || ui.I("MainTerritoryIndex")<0 ||
               ui.I("TileIndex")!=area.I("SettlementCenterTileIndex") || !ExactSite(raw,ui,s.Width,s.Height) ||
               !Areas(ui,"AttachedTerritoryIndices",out var regions) || !regions.Contains(region) ||
               !raw.P("Land").B("ReverseLinks") || !Areas(raw.P("Land"),"Territories",out var areas) ||
               !areas.Contains(region) || !areas.Contains(ui.I("MainTerritoryIndex")) ||
               s.Actual.List("Settlements").Count(q=>q.P("Land").List("Territories").Any(t=>t.D()==region))!=1 ||
               v.List("Settlements").Count(q=>q.I("MainTerritoryIndex")==region ||
                   q.List("AttachedTerritoryIndices").Any(t=>t.D()==region))!=1 ||
               NativeDecimal(raw.At("Construction.Reserve"),s.Scale) is not decimal stock || stock<0 ||
               ui.P("CurrentProductionStock").ValueKind!=JsonValueKind.Number ||
               !ui.P("CurrentProductionStock").TryGetSingle(out float shown) || !float.IsFinite(shown) || shown!=(float)stock)return null;
            return (city,ui.I("TileIndex"),ui.I("MainTerritoryIndex"),stock);
        }
        if(Read(w.Before,a) is not {} u || Read(w.After,b) is not {} v ||
           u.Id!=v.Id || u.Tile!=v.Tile || u.Main!=v.Main)return null;
        return new(u.Id,u.Tile,u.Main,u.Stock,v.Stock);
    }

    static bool? ForestGround(ActionWitness w,SimulationWitness s,J view,ForestStep step)
    {
        int tile=step.Actor.Tile,origin=step.Actor.First.I("TileIndex");
        // ArmyTargetIssue already checked this seat and image hash, the
        // required input/output stamps and the target bit on both masks.
        var own=s.Snapshot.List("Seats").Single(x=>x.I("Seat")==w.Seat);
        foreach(string k in new[]{"ExploredMask","VisibleMask"}){
            if(!own.P(k).TryGetBytesFromBase64(out var bytes) || (bytes[origin>>3]&(1<<(origin&7)))==0)return null;
        }
        if(own.List("Terrain").Where(n=>n.ValueKind==JsonValueKind.Array && n.GetArrayLength()>0 &&
           n[0].D()==tile).Take(2).ToArray() is not [var row] || row.GetArrayLength()!=4 ||
           row[1].D()==null || row[2].D()==null || row[3].ValueKind!=JsonValueKind.String)return null;
        var cell=view.P("Map").List("ExploredHexTiles").Single(n=>n.I("TileIndex")==tile);
        return row[1].D()==cell.I("TerritoryIndex") && row[2].D()==cell.P("Elevation").D() &&
            row[3].GetString()==cell.S("TerrainType");
    }

    static TargetAssessment ForestTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] proof)
    {
        bool Fact(string stage,string key)=>proof.Where(k=>k.Stage==stage).Take(2).ToArray() is [var f] &&
            f.Status=="Match" && f.Key==key && f.Turn==w.T && f.Seat==w.Seat && f.Round==w.Round && f.Frame==w.Frame;
        if(ForestChange(w) is not {} s || !Fact("GameEffect","StartCuttingForest") ||
            a.Scale!=w.Before.P("Economy").I("FixedPointScale") || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            !(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(b.Snapshot,"BeganUtc")))return Unread("UnboundForestStart");
        var actor=s.Actor;
        if(ArmyTargetIssue(w,a,b,actor) is {} unavailable)
            return unavailable with { Evidence=unavailable.State=="Mismatch"?"ForestArmyStateConflict":"NoScopedForestArmy" };
        foreach(var snapshot in new[]{a,b}){
            var raw=Identified(snapshot.Actual,"Armies",actor.Army);
            if(!UniqueKeys(raw) || raw.I("OwnerEmpireIndex")<0)return Unread("MissingForestArmyOwner");
            if(raw.I("OwnerEmpireIndex")!=w.Seat)return Observed(false,"ForestArmyOwnerConflict");
        }
        var first=ForestGround(w,a,w.Before,s);var last=ForestGround(w,b,w.After,s);
        if(!first.HasValue || !last.HasValue)return Unread("MissingVisibleForestTerrain");
        if(!first.Value || !last.Value)return Observed(false,"ForestTerrainConflict");
        var p=s.Work;var area=s.Target.I("TerritoryIndex");
        var detail=new ForestObservation(actor.Army,actor.First.I("TileIndex"),actor.Tile,
            actor.LocatedByOwnRoster?"ExplicitZeroWithOwnRoster":"Matched",s.Target.S("TerrainType"),area,
            p.P("Stock").D()!.Value,p.P("GaugeSize").D()!.Value,p.I("RemainingTurns"),p.P("ProductionGain").D()!.Value,
            p.P("SiegePointNet").D()!.Value,p.P("PollutionGain").D()!.Value,ForestCity(w,a,b,area),
            !Fact("FeedbackFacts","ForestStartCompletionUnconfirmed")?"Unverified":
                w.Primary.S("VerificationMessage")==ForestText(s)?"StartOnly":"ObservedWorkAndForecast");
        return Observed(true,actor.LocatedByOwnRoster?"StartedCuttingForestNoMapHandle":"StartedCuttingForestAtTile")
            with { ForestStartReadback=detail };
    }
}
