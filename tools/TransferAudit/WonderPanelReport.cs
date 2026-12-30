using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static object? WonderNumbers(WonderFigures? a)=>a==null?null:new {
        a.City,a.Slot,QueueUpdated=a.Stamp,ProjectInvested=a.Paid,ProjectCost=a.Price,
        UiInvested=a.Local,UiCost=(decimal?)null,DisplayedPercent=a.Percent
    };

    static string WonderComparison(WonderPoint? opening,WonderWire? received)
    {
        if(received==null)return "NoVerifiedReceipt";
        if(received.At is not {} b)return "UnboundToolClock";
        if(received.Amounts is not {} panel)return "UnsupportedOrAmbiguousLine";
        if(opening?.Figures is not {} a)return "NoVerifiedOpeningAmounts";
        if(opening.T!=received.From.I("Turn") || opening.Seat!=received.From.I("EmpireIndex") ||
           opening.At.Frame!=b.Frame)return "OtherScopeOrFrame";
        bool exact=opening.At==b;
        if(!exact && (b.Observation<=opening.At.Observation || b.Time<=opening.At.Time))return "ClockConflict";
        if(a.Identity!=panel.Identity || a.City!=panel.City || a.Slot!=panel.Slot)return "DifferentSelection";
        return exact ? a==panel?"SameClockNumbersAgree":"SameClockReadingsDiffer"
            : a==panel?"SameFrameLaterObservationNumbersAgree":"SameFrameLaterObservationDiffers";
    }

    // Called at export only, after the receiver provider and all available
    // same-seat action views have been examined. No new observations or checks.
    object WonderPanelReport()
    {
        bool Signed(J c)=>transitProviders.Contains(c.I("CallSequence")) && SignPassage(c);
        object Row(J tool){
            int t=tool.I("Turn"),e=tool.I("EmpireIndex"),seq=tool.I("ProviderCallSequence");
            var clock=CivicPanelClock(tool.P("Delivery"),"Input");
            bool verified=wonderWires.TryGetValue(tool,out var w) && Signed(w.From) && Signed(w.To) &&
                calls.All(c=>c.I("EmpireIndex")!=e || c.I("CallSequence")<=seq ||
                    c.I("CallSequence")>=w.To.I("CallSequence")) &&
                tools.Count(x=>x.I("ProviderCallSequence")==seq && x.S("ToolCallId")==tool.S("ToolCallId"))==1 &&
                !orders.Any(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.S("ToolCallId")==tool.S("ToolCallId"));
            var receipt=verified?w:null;
            var own=wonderPoints.Values.Where(x=>x.T==t && x.Seat==e).ToArray();
            bool Unique(WonderPoint x)=>own.Count(y=>y.At.Observation==x.At.Observation)==1;
            WonderPoint? opening=signOpeningHashes.TryGetValue((t,e),out var hash) &&
                openings.TryGetValue((t,e),out var frame) && wonderPoints.TryGetValue(hash,out var v) &&
                v.T==t && v.Seat==e && v.At.Frame==frame && Unique(v)?v:null;
            var origin=opening==null?null:WonderSource(opening);
            bool both=origin!=null && opening?.Figures is {} first &&
                investmentInputs.Where(x=>x.Turn==t && x.Seat==e && x.Frame==origin.Frame &&
                    x.Digest.Same(origin.ViewSha256) && x.Field=="Site"+first.City+"Q0.Invested").Take(2).ToArray() is [var sent] &&
                sent is {ProjectPair:true,LocalPair:true,Result:"BothLevelsInOpening",CityUi:"0",CitySimulation:"0"} &&
                sent.QueueStamp==first.Stamp &&
                calls.Where(c=>c.I("CallSequence")==sent.Call && c.I("Turn")==t && c.I("EmpireIndex")==e &&
                    c.I("Round")==1 && c.I("SubPhaseIndex")==1).ToArray() is [var call] && Signed(call);
            var at=receipt?.At;
            var compare=WonderComparison(opening,receipt);
            var same=own.Where(x=>x.At.Observation==at?.Observation).ToArray();
            bool unindexed=at!=null && views.Any(x=>x.I("Turn")==t && x.I("Seat")==e &&
                x.I("SandboxFrame")==at.Value.Frame && !wonderPoints.ContainsKey(x.S("Sha256")));
            string scope=at==null?"Unbound":unindexed?"IncompleteViewIndex":same.Length==0?"NoExactToolView":
                same.Length!=1 || same[0].At!=at || opening!=null && same[0].Empire!=opening.Empire?
                    "AmbiguousViewOrClock":"ExactIndexedView";
            var point=scope=="ExactIndexedView"?same[0]:null;
            var direct=point==null?null:WonderSource(point);
            bool linked=point?.Figures!=null && receipt?.Amounts!=null && receipt.Amounts==point.Figures &&
                compare!="ClockConflict";
            bool allowed=linked || compare is "SameClockNumbersAgree" or "SameFrameLaterObservationNumbersAgree" or
                "SameClockReadingsDiffer" or "SameFrameLaterObservationDiffers";
            return new{Turn=t,Seat=e,Round=tool.I("Round"),Issued=seq,Receiver=receipt?.To.I("CallSequence"),
                Position=receipt?.Position,BatchSize=receipt?.Batch,Frame=clock?.Frame,Observation=clock?.Observation,
                Envelope=receipt==null?w==null?"NoExactOrderedEcho":"ProviderOrOrderUnbound":"ExactToolBody",
                ReceiptBodySha256=receipt?.BodyHash,Panel=allowed?WonderNumbers(receipt?.Amounts):null,
                OpeningFrame=opening?.At.Frame,OpeningObservation=opening?.At.Observation,OpeningViewSha256=opening?.Digest,
                Opening=WonderNumbers(opening?.Figures),OpeningBothAmountsReceived=both,
                OpeningNative=origin==null?"Unverified":"StampedLocalAndProject",OpeningRevision=origin?.Revision,
                OpeningNativeSha256=origin?.SimulationSha256,
                OpeningLocalSources=origin==null?null:new{ProjectionInvested=0,CityInvested=0,ProjectionCost="MaxSentinel",CityCost="MaxSentinel",UiCost="Null"},
                Comparison=compare,ToolView=scope,ToolViewSha256=point?.Digest,ToolAmountsMatchExactView=linked,
                ToolNative=direct==null?"Unverified":linked?"ExactViewAmountsConfirmed":"NoBoundPanelAmounts",
                ToolNativeSha256=direct?.SimulationSha256,ToolRevision=direct?.Revision,
                SameFrameGapTicks=at is {} stamp && opening!=null && opening.At.Frame==stamp.Frame?
                    (stamp.Time-opening.At.Time).Ticks:(long?)null};
        }
        var rows=tools.Where(WonderTab).Select(Row).ToArray();
        return new{DiagnosticOnly=true,ScoreChange=0,
            Scope="One own project with one contributing city at slot zero. An opening is not a later tool view. Queue stamp is not a capture time. No contribution, action, cause or score credit.",
            Rows=rows};
    }
}
