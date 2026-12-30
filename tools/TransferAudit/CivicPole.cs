using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The Bridge evaluates the ruler over the complete integer domain. Section
    // indices start over in each orientation. Never infer limits from player text.
    readonly record struct CivicBand(int Low,int High,string Side,int Index);
    static CivicBand[]? CivicRuler(J axis,int value)
    {
        if(!UniqueKeys(axis) || !axis.B("IsActive") || axis.I("SectionIndex")<0)return null;
        var result=new List<CivicBand>();
        var seen=new HashSet<(string,int)>();
        foreach(var s in axis.List("Sections")){
            string side=s.S("Orientation");int slot=s.I("SectionIndex");
            if(!s.P("Minimum").TryNumber53(out int low) || !s.P("Maximum").TryNumber53(out int high) ||
               low>high || low==int.MinValue || high==int.MaxValue ||
               result.Count!=0 && (long)result[^1].High+1!=low || slot<0 ||
               string.IsNullOrWhiteSpace(side) || side!=side.Trim() || !seen.Add((side,slot)))return null;
            result.Add(new(low,high,side,slot));
        }
        if(result.Count<3 || result[^1].High<=0 || -(long)result[0].Low!=result[^1].High ||
            result.Count(s=>s.Low<=value && value<=s.High && s.Side==axis.S("OrientationName") &&
                s.Index==axis.I("SectionIndex"))!=1)return null;
        return result.ToArray();
    }

    // A stationary boundary requires a separately verified outward shift.
    // The established moving-pole path continues to require actual movement.
    static bool CivicPole(ActionWitness w,J initial,J active,J left,J right,int index,int from,int to,int delta,bool stationary=false)
    {
        long target=(long)from+delta;
        if(stationary!=(from==to) || !stationary && Math.Sign((long)to-from)!=Math.Sign(delta) ||
            CivicRuler(left,from) is not {} before || CivicRuler(right,to) is not {} after ||
            !before.SequenceEqual(after) || Math.Abs((long)delta)>(long)before[^1].High-before[0].Low ||
            !(target>before[^1].High && to==before[^1].High || target<before[0].Low && to==before[0].Low))return false;
        string axis=left.S("AxisName");
        if(stationary){
            if(axis.Length is <1 or >80 || !axis.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_') ||
               right.S("AxisName")!=axis || left.I("SectionIndex")!=right.I("SectionIndex") ||
               left.S("OrientationName")!=right.S("OrientationName") ||
               !(delta<0 && from==before[0].Low || delta>0 && from==before[^1].High) ||
               !UniqueKeys(initial) || !UniqueKeys(active))return false;
            bool Identical(J c){
                var ix=c.I("ChoiceIndex");
                return UniqueKeys(c) && active.List("Choices").Where(x=>x.I("ChoiceIndex")==ix).Take(2).ToArray() is [var other] &&
                    UniqueKeys(other) && c.S("Name")==other.S("Name") && c.S("ShiftAxis")==other.S("ShiftAxis") &&
                    c.P("ShiftDelta").ValueKind==other.P("ShiftDelta").ValueKind && c.P("ShiftDelta").D()==other.P("ShiftDelta").D();
            }
            if(!initial.List("Choices").All(Identical))return false;
        }
        var p=w.Before.P("Meta");var q=w.After.P("Meta");
        if(w.Round<1 || !UniqueKeys(w.Primary) || w.Primary.I("OutcomeKind")!=1 ||
           !(Stamp(p,"CapturedAtUtc")<Stamp(q,"CapturedAtUtc")) ||
           initial.P("ActiveChoiceName").ValueKind!=JsonValueKind.String ||
           active.S("ActivateFailureFlags")!="MustBeAvailable" ||
           active.P("CanEnactNow").ValueKind!=JsonValueKind.False ||
           active.List("Choices").Where(x=>x.I("ChoiceIndex")==index).ToArray() is not [var chosen] ||
           chosen.S("ShiftAxis")!=axis || !chosen.P("ShiftDelta").TryNumber53(out int also) || also!=delta)return false;
        var choices=initial.List("Choices").ToDictionary(c=>c.I("ChoiceIndex"),c=>c.S("Name"));
        if(choices.Count<2 || active.List("Choices").Count()!=choices.Count ||
            active.List("Choices").Any(x=>choices.GetValueOrDefault(x.I("ChoiceIndex"))!=x.S("Name")))return false;
        int scale=w.Before.P("Economy").I("FixedPointScale");
        foreach(var view in new[]{w.Before,w.After}){
            var m=view.P("Meta");var book=view.P("CultureAndCivics");var e=view.P("Economy");
            if(!UniqueKeys(m)|| !UniqueKeys(book) || !UniqueKeys(e) ||
               m.S("BridgeVersion")!="0.6.20" || m.P("WorldSeed").Known() ||
               m.P("SeatObservationSequence").ValueKind!=JsonValueKind.Number ||
               !m.P("SeatObservationSequence").TryGetInt64(out long obs) || obs<=0 ||
               book.List("IdeologicalAxes").Count(x=>x.S("AxisName").Same(axis))!=1 ||
               e.I("FixedPointScale")!=scale || NativeDecimal(e.P("InfluenceStockRaw"),scale)!=e.P("InfluenceStockExact").D())return false;
        }
        return true;
    }

    // Keep activation evidence separate from the addressed follow-up. Strict
    // overshoots must include exactly one matching ruler and the signed order core.
    static bool ReceivedCivicPole(ActionWitness w,J tool,LawRecord law)
    {
        if(w.Delivery!=null || w.ExactReceiver<=tool.I("ProviderCallSequence") ||
            !tool.At("Delivery.OrderText").Known() || !CheckedCivicReply(w,tool,law) ||
            BoundOrderBody(w,tool) is not {} core || core!="SUCCESS: "+w.Primary.S("VerificationMessage") ||
            core.Contains('\r') || core.Contains('\n') ||
            w.After.P("CultureAndCivics").List("IdeologicalAxes").Where(
                a=>a.S("AxisName")==law.Axis).Take(2).ToArray() is not [var axis] ||
            CivicRuler(axis,law.Later) is not {Length:>2} bands ||
            law.Later!=bands[0].Low && law.Later!=bands[^1].High)return false;
        string marker=FormattableString.Invariant(
            $"(Sections={bands.Length}, clamped at axis pole `[{bands[0].Low:+0;-0;0}..{bands[^1].High:+0;-0;0}]`)");
        int at=core.IndexOf(marker,StringComparison.Ordinal);
        return at>core.IndexOf("Previous value=",StringComparison.Ordinal) &&
            new[]{"Previous value=","Selected choiceIndex=","clamped at axis pole","Quote agrees with the net decrease.",
                "pre-order quote ","(Sections=","SUCCESS: "}.All(x=>core.Split(x,StringSplitOptions.None).Length==2);
    }

    static bool CivicPoleBook(SimulationWitness s,J view,LawRecord law)
    {
        var book=s.Actual.P("OwnLaws");
        return s.Scale==view.P("Economy").I("FixedPointScale") && UniqueKeys(s.Actual) &&
            book.List("Laws").Count(x=>x.S("Id").Same(law.Id))==1 &&
            book.List("Axes").Count(x=>x.S("Axis").Same(law.Axis))==1;
    }
}
