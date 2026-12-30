using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Enacting a choice and changing an ideology score are separate observations.
    // A score at an actual section boundary may have no room in the selected direction.
    internal static string UnchangedCivicLimit(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        CivicStateDto original,CivicStateDto current,Dictionary<string,string> parameters)
    {
        if (!PlayerViewBoundary.SameFrameScope(before,after) || !ValidCivicSelection(original,current,parameters) ||
            before.Meta is not {IsAlive:true,WorldSeed:null,SeatObservationSequence:>0} a ||
            after.Meta is not {IsAlive:true,WorldSeed:null,SeatObservationSequence:>0} b ||
            a.SandboxFrame<0 || b.SandboxFrame<=a.SandboxFrame || a.CapturedAtUtc==default ||
            a.CapturedAtUtc>=b.CapturedAtUtc || a.SeatObservationSequence>=b.SeatObservationSequence ||
            a.BridgeVersion!=b.BridgeVersion || !PlayerViewBoundary.SupportsLiveOrders(a.BridgeVersion) ||
            string.IsNullOrWhiteSpace(a.GameId) || string.IsNullOrWhiteSpace(a.LoadId) ||
            before.UnavailableSections is not { Count:0 } || after.UnavailableSections is not { Count:0 } ||
            before.CultureAndCivics?.IdeologicalAxes is not {} axes || after.CultureAndCivics?.IdeologicalAxes is not {} next ||
            current.Choices is not {Count:>=2} || original.Choices.Count!=current.Choices.Count ||
            !original.CanEnactNow || original.ActivateFailureFlags!="None" ||
            current.CanEnactNow || current.ActivateFailureFlags!="MustBeAvailable")return "";
        if(!original.Choices.OrderBy(c=>c.ChoiceIndex).Select(c=>(c.ChoiceIndex,c.Name,c.ShiftAxis,c.ShiftDelta))
             .SequenceEqual(current.Choices.OrderBy(c=>c.ChoiceIndex).Select(c=>(c.ChoiceIndex,c.Name,c.ShiftAxis,c.ShiftDelta))))return "";
        var selection=original.Choices.Single(c=>c.Name==current.ActiveChoiceName);
        string key=selection.ShiftAxis;
        if(string.IsNullOrEmpty(key) || key.Length>80 || !key.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_') ||
           selection.ShiftDelta is not int delta || delta==0 ||
           axes.Where(x=>x!=null && string.Equals(x.AxisName,key,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray() is not [var left] ||
           next.Where(x=>x!=null && string.Equals(x.AxisName,key,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray() is not [var right] ||
           left.AxisName!=key || right.AxisName!=key || !left.IsActive || !right.IsActive ||
           left.Value!=right.Value || left.SectionIndex!=right.SectionIndex || left.OrientationName!=right.OrientationName ||
           string.IsNullOrWhiteSpace(left.OrientationName) || string.IsNullOrWhiteSpace(right.LocalizedAxisName) ||
           !AtSelectedLimit(left,right,delta))return "";
        return FormattableString.Invariant($" | Ideology {key} stayed at the {(delta<0?"lower":"upper")} limit {left.Value}. Selected shift {delta:+0;-0;0}, observed change 0 ({left.Value} -> {right.Value}).");
    }

    private static bool AtSelectedLimit(IdeologicalAxisDto left,IdeologicalAxisDto right,int delta)
    {
        var old=left.Sections;var now=right.Sections;
        if(old is not {Count:>=3} || now==null || old.Count!=now.Count)return false;
        var slots=new HashSet<(string,int)>();
        int matches=0;
        for(int i=0;i<old.Count;i++){
            var x=old[i];var y=now[i];
            if(x==null || y==null || x.Minimum>x.Maximum || x.Minimum==int.MinValue || x.Maximum==int.MaxValue ||
               string.IsNullOrWhiteSpace(x.Orientation) || x.Orientation!=x.Orientation.Trim() || x.SectionIndex<0 ||
               !slots.Add((x.Orientation,x.SectionIndex)) || i>0 && (long)old[i-1].Maximum+1!=x.Minimum ||
               (x.Orientation,x.SectionIndex,x.Minimum,x.Maximum)!=(y.Orientation,y.SectionIndex,y.Minimum,y.Maximum))return false;
            if(x.Minimum<=left.Value && left.Value<=x.Maximum &&
               x.Orientation==left.OrientationName && x.SectionIndex==left.SectionIndex)matches++;
        }
        int low=old[0].Minimum, high=old[^1].Maximum;
        return matches==1 && high>0 && -(long)low==high && Math.Abs((long)delta)<=(long)high-low &&
            (delta<0 && left.Value==low || delta>0 && left.Value==high);
    }
}
