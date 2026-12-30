using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The game's current enactment price can change at repeal. Keep the
    // pre-action quote, the observed change and the next offer distinct.
    internal static bool RepealReadback(int seat, GameActionCommandDto cmd, GameActionResultDto receipt,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after, Dictionary<string,string> p,
        out string evidence)
    {
        evidence="";
        if (p is not {Count:1} || !p.TryGetValue("civicName",out var id) || string.IsNullOrWhiteSpace(id) ||
            cmd is not {ActionType:"cancel_civic"} || string.IsNullOrWhiteSpace(cmd.ActionId) ||
            receipt is not {Succeeded:true,IsTimeout:false,ActionType:"cancel_civic",OrderType:"OrderCancelCivic",
                OrderResponse:"Valid",PostOrderResponse:"Valid"} || receipt.ActionId!=cmd.ActionId ||
            !ConsistentNativeResult(receipt) || !PlayerViewBoundary.SameFrameScope(before,after) ||
            !IdentifiedObservation(before) || !IdentifiedObservation(after) ||
            seat<0 || before.Meta.EmpireIndex!=seat || before.Meta.Turn<1 ||
            !before.Meta.IsAlive || !after.Meta.IsAlive || before.Meta.SandboxFrame>=after.Meta.SandboxFrame ||
            string.IsNullOrWhiteSpace(before.Meta.BridgeVersion) || before.Meta.BridgeVersion!=after.Meta.BridgeVersion ||
            before.Meta.SeatObservationSequence is not >0 || after.Meta.SeatObservationSequence is not >0 ||
            after.Meta.SeatObservationSequence<=before.Meta.SeatObservationSequence ||
            before.UnavailableSections is not {Count:0} || after.UnavailableSections is not {Count:0} ||
            before.CultureAndCivics is not {Civics:not null} a || after.CultureAndCivics is not {Civics:not null} b)
            return false;
        bool Identified(CivicStateDto? c)=>c!=null && string.Equals(id,c.DefinitionName,StringComparison.OrdinalIgnoreCase);
        if(a.Civics.Where(Identified).Take(2).ToArray() is not [var prior] ||
           b.Civics.Where(Identified).Take(2).ToArray() is not [var current] ||
           prior.DefinitionName!=id || current.DefinitionName!=id || prior.Status!="Enacted" ||
           string.IsNullOrWhiteSpace(prior.ActiveChoiceName) || current.Status=="Enacted" ||
           string.IsNullOrWhiteSpace(current.Status) || !string.IsNullOrEmpty(current.ActiveChoiceName))return false;
        if(a.CanAffordCancelCivic!=true || prior.CancelFailureFlags!="None" || prior.IsReversible!=true ||
           a.CancelCivicInfluenceCostExact is not decimal quote || quote<0 ||
           before.Economy?.InfluenceStockExact is not decimal first || first<quote ||
           after.Economy?.InfluenceStockExact is not decimal last || last<0)return true;
        var net=first-last;
        string diff=net==quote?FormattableString.Invariant($"net decrease {net:G29}. "):
            FormattableString.Invariant($"net change {last-first:G29} differs from the quote. ");
        evidence=FormattableString.Invariant($"Repeal quote {quote:G29} Influence, balance {first:G29} -> {last:G29}, ")+diff;
        CivicChoiceDto? Choice(CivicStateDto law){
            var list=law.Choices;
            if(list==null || list.Count==0 || list.Any(x=>x==null || x.ChoiceIndex<0 || string.IsNullOrWhiteSpace(x.Name)) ||
                list.Select(x=>x.ChoiceIndex).Distinct().Count()!=list.Count ||
                list.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=list.Count)return null;
            return list.SingleOrDefault(c=>c.Name==prior.ActiveChoiceName);
        }
        if(Choice(prior) is not {ShiftDelta:int shift} item || shift==0 || string.IsNullOrWhiteSpace(item.ShiftAxis) ||
           Choice(current) is not {} same || same.ChoiceIndex!=item.ChoiceIndex || same.ShiftAxis!=item.ShiftAxis ||
           same.ShiftDelta!=shift || a.IdeologicalAxes==null || b.IdeologicalAxes==null ||
           a.IdeologicalAxes.Where(x=>x?.AxisName==item.ShiftAxis).Take(2).ToArray() is not [var from] ||
           b.IdeologicalAxes.Where(x=>x?.AxisName==item.ShiftAxis).Take(2).ToArray() is not [var to] ||
           !from.IsActive || !to.IsActive)return true;
        string limit="";
        if((long)from.Value-to.Value!=shift){
            if(current.Status!="Available" || first-last!=quote || before.Meta.WorldSeed.HasValue || after.Meta.WorldSeed.HasValue ||
                before.Meta.CapturedAtUtc==default || after.Meta.CapturedAtUtc<=before.Meta.CapturedAtUtc ||
                !VisibleAxisLimit(from,to,shift))return true;
            limit=FormattableString.Invariant($"The observed value reached the displayed {(shift>0?"lower":"upper")} limit of {to.Value}. ");
        }
        evidence+=FormattableString.Invariant($"Removed choice `{item.Name}`. {item.ShiftAxis} value {from.Value} -> {to.Value}. ")+limit;
        return true;
    }

    // The displayed sections are the only authority for this game's limits.
    internal static bool VisibleAxisLimit(IdeologicalAxisDto a,IdeologicalAxisDto b,int removed)
    {
        if(a==null || b==null || string.IsNullOrWhiteSpace(a.AxisName) || b.AxisName!=a.AxisName ||
            !a.IsActive || !b.IsActive || a.Value==b.Value || removed is 0 or int.MinValue or int.MaxValue ||
            a.Sections is not {Count:>=2 and <=128} first || b.Sections is not {} last || first.Count!=last.Count)
            return false;
        var seen=new HashSet<(string,int)>();
        bool prior=false,current=false;
        for(int i=0;i<first.Count;i++){
            var x=first[i];var y=last[i];
            if(x==null || y==null || string.IsNullOrWhiteSpace(x.Orientation) || x.Orientation!=y.Orientation ||
                x.Minimum!=y.Minimum || x.Maximum!=y.Maximum || x.Minimum>x.Maximum ||
                x.Minimum==int.MinValue || x.Maximum==int.MaxValue || x.SectionIndex<0 || x.SectionIndex!=y.SectionIndex ||
                !seen.Add((x.Orientation,x.SectionIndex)) || i>0 && (long)first[i-1].Maximum+1!=x.Minimum)return false;
            bool Includes(IdeologicalAxisDto axis)=>axis.Value>=x.Minimum && axis.Value<=x.Maximum &&
                axis.OrientationName==x.Orientation && axis.SectionIndex==x.SectionIndex;
            prior|=Includes(a);current|=Includes(b);
        }
        long projected=(long)a.Value-removed;
        return prior && current && first[0].Minimum<0 && first[^1].Maximum>0 &&
            (projected<first[0].Minimum && b.Value==first[0].Minimum ||
             projected>first[^1].Maximum && b.Value==first[^1].Maximum);
    }
}
