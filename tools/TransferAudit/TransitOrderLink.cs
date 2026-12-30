using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Discrete observations only. This reader has no access to a later load,
    // to unpaired raw samples, or to any other seat's army observations.
    sealed record TransitClock(string Empire,string Bridge,bool Wrap,long Sequence,DateTimeOffset Captured);
    readonly Dictionary<string,TransitClock> transitClocks=new(StringComparer.OrdinalIgnoreCase);
    void RememberTransitClock(J view,string hash)
    {
        // ReadView has already matched the sealed game/load, seat, turn,
        // frame and view digest. Store only this seat's clock and identity.
        var m=view.P("Meta");
        if(!directByView.ContainsKey(hash) || !m.B("IsAlive") || m.P("WorldSeed").Known() ||
           !IsReadyFlag(m,"WorldWrap") || !PositiveId(m.P("EmpireGuid").Value()) ||
           string.IsNullOrWhiteSpace(m.S("BridgeVersion")) || !HasRows(view,"UnavailableSections") ||
           view.List("UnavailableSections").Any() || m.P("SeatObservationSequence").ValueKind!=JsonValueKind.Number ||
           !m.P("SeatObservationSequence").TryGetInt64(out long seq) || seq<=0 ||
           Stamp(m,"CapturedAtUtc") is not {} read || read==default)return;
        transitClocks.TryAdd(hash,new(m.P("EmpireGuid").Value(),m.S("BridgeVersion"),m.B("WorldWrap"),seq,read));
    }
    sealed record TransitPoint(SimulationWitness Source,TransitClock Clock,int At,int? Destination,string[] Roster);
    sealed record TransitOrder(Outcome Result,TargetAssessment Target,TransitPoint Start,TransitPoint End,
        J Parameters,int Index,bool Delivered);

    TransitPoint? ReadTransitPoint(string? key,string? seal,string id,int seat,int turn,int frame)
    {
        if(key is not {Length:64} || !PositiveId(id) || game=="" || load=="" || seat<0 ||
           !transitClocks.TryGetValue(key,out var clock) || !directByView.TryGetValue(key,out var s) || s.NativeSha256!=seal || s.Viewer!=seat || s.Turn!=turn ||
           s.Frame!=frame || s.Width<=0 || s.Height<=0 || s.Scale<=0 || s.Actual.ValueKind!=JsonValueKind.Object ||
           !observationProof.TryGetValue(key,out var o) || o.Clock!="AsOf" || !o.SimulationAligned ||
           o.Turn!=turn || o.Seat!=seat || o.Frame!=frame)return null;
        var sample=s.Snapshot;var sim=s.Actual;
        if(TravelVersion(sample)!=1 || sample.S("Game")!=game || sample.S("Load")!=load ||
           sample.I("DetailSchema")!=3 || sample.I("Turn")!=turn || sample.I("Frame")!=frame ||
           sample.I("One")!=s.Scale || sample.I("Revision")<0 || sample.I("Tiles")!=(long)s.Width*s.Height ||
           Stamp(sample,"BeganUtc") is not {} start || Stamp(sample,"Utc") is not {} end || start==default || start>end || end>clock.Captured ||
           sim.I("TravelReadback")!=1 || sim.I("Seat")!=seat || !PublishedAt(sim.I("Frame"),frame) ||
           sample.List("Seats").Where(z=>z.I("Seat")==seat).Take(2).ToArray() is not [var own] ||
           !own.P("Simulation").Known() || Digest(own.P("Simulation").GetRawText())!=seal || Digest(sim.GetRawText())!=seal)return null;
        var travel=Identified(sim,"Travel",id);var army=Identified(sim,"Armies",id);
        var ids=army.List("Units").Select(u=>u.Value()).Order().ToArray();
        int x=army.I("Column"),y=army.I("Row");
        if(travel.I("Viewer")!=seat || !IsReadyFlag(travel,"Active") || x<0 || x>=s.Width || y<0 || y>=s.Height ||
           travel.I("Column")!=x || travel.I("Row")!=y || ids.Length==0 || !UniquePositive(ids) ||
           !travel.List("Units").Select(u=>u.P("Id").Value()).Order().SequenceEqual(ids) ||
           sim.List("Armies").Any(q=>q.P("Id").Value()!=id && q.List("Units").Any(u=>ids.Contains(u.Value()))) ||
           sim.List("Travel").Any(q=>q.P("Id").Value()!=id && q.List("Units").Any(u=>ids.Contains(u.P("Id").Value()))))return null;
        int? dst=travel.B("Active")?travel.I("Destination"):null;
        if(dst.HasValue ? dst<0 || dst>=sample.I("Tiles") : travel.P("Destination").ValueKind!=JsonValueKind.Null)return null;
        return new(s,clock,x+y*s.Width,dst,ids);
    }

    static bool LaterPoint(TransitPoint left,TransitPoint right)
    {
        var a=left.Source;var b=right.Source;
        return a.Viewer==b.Viewer && a.Width==b.Width && a.Height==b.Height && a.Scale==b.Scale &&
          b.Frame>a.Frame && b.Turn>=a.Turn && b.Turn-a.Turn<=1 && left.Roster.SequenceEqual(right.Roster) &&
          left.Clock.Empire==right.Clock.Empire && left.Clock.Bridge==right.Clock.Bridge &&
          left.Clock.Wrap==right.Clock.Wrap && left.Clock.Sequence<right.Clock.Sequence &&
          left.Clock.Captured<Stamp(b.Snapshot,"BeganUtc");
    }

    TransitOrder? MatchTransitOrder(int index,string army)
    {
        var cmd=orders[index];var p=cmd.P("Parameters");
        int t=cmd.I("Turn"),e=cmd.I("EmpireIndex"),phase=cmd.I("SubPhaseIndex");
        string action=cmd.S("ActionId"),receipt=cmd.S("ReceiptId"),kind=cmd.S("ActionType");
        bool Same(J j)=>j.I("Turn")==t && j.I("EmpireIndex")==e &&
            (j.S("ReceiptId")==receipt || j.S("ToolCallId")==action || j.S("ActionId")==action);
        if(action=="" || receipt=="" || cmd.S("ToolCallId")!=action || cmd.S("Outcome")!="Applied" ||
           !SuccessfulOrder(cmd) || !Dispatched(cmd) || kind is not ("further_actions" or "move_army") ||
           cmd.S("OrderType")!=(kind=="move_army"?"OrderGoTo":"OrderFurtherActions") ||
           p.ValueKind!=JsonValueKind.Object || !UniqueKeys(p) || orders.Count(Same)!=1 ||
           tools.Where(Same).Take(2).ToArray() is not [var tool] || !AttemptIds(cmd,tool,phase,0,1) ||
           !tool.B("Succeeded") || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
           tool.I("VerifiedActions")!=1 || !attemptLinks.TryGetValue(cmd,out var links) ||
           links is not [{Slot:0,Count:1} link] || link.Digest!=Digest(receipt) || link.Call!=tool.I("ProviderCallSequence") ||
           !byAction.TryGetValue((t,e,action),out var os) || os is not [var x] || x.Sequence!=link.Call ||
           x.Ordinal!=0 || x.Turn!=t || x.Seat!=e || x.Round!=cmd.I("Round") || x.Action!=kind || x.Tool!=tool.S("ToolName") ||
           x.Tool!=(kind=="move_army"?"move_army":"army_upkeep") || x.Acknowledged!="Match" || !x.NativePaired ||
           !Timed(x.Before,x.After) || x.Before?.SimulationAligned!=true || x.After?.SimulationAligned!=true ||
           directTargets.Where(q=>ReferenceEquals(x,q.Order)).Take(2).ToArray() is not [var target])return null;
        var proof=target.Evidence;
        if(ReadTransitPoint(proof.Pre,proof.NativeBefore,army,e,t,x.InputFrame) is not {} a ||
           ReadTransitPoint(proof.Post,proof.NativeAfter,army,e,t,x.Frame) is not {} b ||
           x.Before!=observationProof[proof.Pre!] || x.After!=observationProof[proof.Post!] ||
           !WitnessPair(a.Source,b.Source,t,e,x.InputFrame,x.Frame) || !LaterPoint(a,b))return null;
        var obs=tool.P("Observation");var d=tool.P("Delivery");
        if(obs.S("GameId")!=game || obs.S("LoadId")!=load || obs.I("Turn")!=t || obs.I("EmpireIndex")!=e ||
           obs.List("ActionIds").ToArray() is not [var id] || id.ValueKind!=JsonValueKind.String || id.Value()!=action ||
           obs.I("InputFrame")!=x.InputFrame || obs.I("ReturnedFrame")!=x.Frame ||
           d.I("Schema")!=1 || d.I("InputFrame")!=x.InputFrame || d.I("ReturnedFrame")!=x.Frame ||
           d.P("InputObservation").D()!=a.Clock.Sequence || d.P("ReturnedObservation").D()!=b.Clock.Sequence ||
           Stamp(d,"InputCapturedAtUtc") is not {} input || Stamp(d,"ReturnedCapturedAtUtc") is not {} returned ||
           input!=a.Clock.Captured || returned!=b.Clock.Captured)return null;
        if(kind=="move_army"){
            if(x.State!="InTransit" || proof.State!="InTransit" || proof.Evidence!="ConfirmedRouteOnly" ||
               !transitProofs.TryGetValue(proof,out var tr) || tr.ActionSha!=Digest(action) || tr.ReceiptSha!=Digest(receipt) ||
               tr.Phase!=phase || tr.Leg is not {} leg || leg.Army!=army || p.S("armyGuid")!=army ||
               p.S("tileIndex")!=leg.Target.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
               leg.Members!=a.Roster.Length || a.At!=leg.From || b.At!=leg.To || b.Destination!=leg.Target ||
               b.At==leg.Target || a.At==leg.Target)return null;
        }else if(!ConfirmedTarget(target) || proof.Evidence!="OwnRouteContinuationAndMovement")return null;
        return new(x,proof,a,b,p,index,link.State=="ExactToolBody" && FullyReturned(x));
    }
}
