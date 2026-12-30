using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The city reports a definition and a category, not a persistent status instance ID.
    // Keep the original empty-list path separate from this disjoint expired window.
    static bool TimedFoodPrior(ActionWitness w,CashPurchase c,J current)
    {
        if(JoinedNumber(w.Before.At("Meta.EmpireGuid")) is not {Length:>0} empire ||
           JoinedNumber(w.After.At("Meta.EmpireGuid"))!=empire ||
           c.First.List("ActiveStatuses").ToArray() is not [var old] ||
           old.S("DefinitionName")!=current.S("DefinitionName") || old.S("CategoryName")!=current.S("CategoryName") ||
           old.S("State")!="TimedOut" || old.I("RemainingTurns")!=0 ||
           old.I("InitialDuration")!=current.I("InitialDuration") || old.I("TurnWhenApplied")<=0 ||
           (long)old.I("TurnWhenApplied")+old.I("InitialDuration")>=w.T ||
           w.Args.ValueKind!=JsonValueKind.Object || w.Args.EnumerateObject().Count()!=3 ||
           w.Args.I("index")!=0 || w.Args.S("cityId")!=c.City || w.Args.S("mode")!="money" ||
           !UniqueKeys(w.Parameters) || w.Parameters.S("constructionIndex")!="0" ||
           w.Parameters.S("constructionId")!=c.Construction || w.Parameters.S("settlementGuid")!=c.City ||
           c.First.P("SettlementGuid").Value()!=c.City || c.Last.P("SettlementGuid").Value()!=c.City ||
           c.First.P("TileIndex").D()!=c.Last.P("TileIndex").D())return false;
        var queue=c.First.List("ConstructionQueue").ToArray();var kept=c.Last.List("ConstructionQueue").ToArray();
        return queue.Length==kept.Length+1 && queue[0].P("ConstructionId").Value()==c.Construction &&
            queue.All(q=>q.S("Category")!="" && q.S("Category")!="EmpireWideConstructionParticipation") &&
            kept.Select((row,i)=>SameQueueItem(queue[i+1],row,false) &&
                row.S("Category")==queue[i+1].S("Category") &&
                row.I("TargetColumn")==queue[i+1].I("TargetColumn") &&
                row.I("TargetRow")==queue[i+1].I("TargetRow")).All(x=>x);
    }

    static bool TimedFoodOrder(ActionWitness w,J row,J tool,int slot,int count)=>
        OwnSingleActionBound(w,row,tool,slot,count,"city_buyout") &&
        DraftCancellationClock(tool,w.Before,w.After) && tool.S("ToolCallId")==w.Primary.S("ActionId") &&
        w.Before.At("Meta.BridgeVersion").Value()==w.After.At("Meta.BridgeVersion").Value() &&
        w.Before.At("Meta.BridgeVersion").Value()!="" &&
        !w.Before.At("Meta.WorldSeed").Known() && !w.After.At("Meta.WorldSeed").Known();

    // Only a bound, unchanged tool body can attest a renewal receipt. The original
    // two-line payment ticket never earns the third (status and gross food) line.
    static bool TimedFoodPacket(ActionWitness w,J row,J tool,bool detailed)
    {
        var d=tool.P("Delivery");var note=w.Primary.S("VerificationMessage");
        return w.ExactReceiver>tool.I("ProviderCallSequence") && BoundOrderScope(w,tool) &&
            VerifiedBody(d,w.Body)==w.Body && !string.IsNullOrEmpty(note) &&
            row.S("VerificationMessage")==note && note.Split('\n').Length==(detailed?3:2) &&
            w.Body.StartsWith("SUCCESS: "+note+"\n",StringComparison.Ordinal) &&
            new[]{"OrderText","MovementAlert","PanelAlert","ReadAlert","March"}.All(k=>!d.P(k).Known());
    }

    // Timing and raw output are independent of the UI status. The latter is never
    // attributed to the native reader, even when all numeric projections agree.
    static bool TimedFoodNative(ActionWitness w,CashPurchase c,SimulationWitness a,SimulationWitness b)
    {
        bool Frame(SimulationWitness s,J v)
        {
            var meta=v.P("Meta");var snap=s.Snapshot;var sim=s.Actual;
            return snap.I("DetailSchema")==3 && snap.I("One")==s.Scale && snap.I("Revision")>=0 &&
                snap.I("Turn")==w.T && snap.I("Frame")==s.Frame && snap.I("Tiles")==(long)s.Width*s.Height &&
                snap.S("Game")==meta.S("GameId") && snap.S("Load")==meta.S("LoadId") &&
                snap.I("EconomicReadback")==1 && Stamp(snap,"BeganUtc") is {} began &&
                Stamp(snap,"Utc") is {} ended && began<=ended && ended<=Stamp(meta,"CapturedAtUtc") &&
                snap.List("Seats").Where(x=>x.I("Seat")==w.Seat).Take(2).ToArray() is [var seat] &&
                seat.P("Simulation").ValueKind==JsonValueKind.Object &&
                Digest(seat.P("Simulation").GetRawText())==s.NativeSha256 && Digest(sim.GetRawText())==s.NativeSha256 &&
                Identified(sim,"Settlements",c.City).Known();
        }
        return Frame(a,w.Before) && Frame(b,w.After) &&
            Stamp(b.Snapshot,"BeganUtc")>Stamp(w.Before.P("Meta"),"CapturedAtUtc");
    }
}
