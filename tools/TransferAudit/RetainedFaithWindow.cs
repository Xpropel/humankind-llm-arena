using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // This global index interleaves viewers. Verify the full ordered span and
    // inspect only index, turn and seat for intervening entries. No other
    // viewer's action, payload, receipt or state participates.
    static bool FaithSeatWindow(J[] entries,J pre,J post,int turn,int seat,int seats)
    {
        int a=pre.I("Seq"),b=post.I("Seq");
        if(a<1 || b<=a || turn<=0 || seat<0 || seat>=seats || seats<=0 ||
            b-(long)a>=entries.Length || pre.I("Seat")!=seat || post.I("Seat")!=seat ||
            pre.I("Turn")!=turn || post.I("Turn")!=turn)return false;
        long expected=a;
        foreach(var entry in entries){
            int n=entry.I("Seq");
            if(n<1)return false;
            if(n<a || n>b)continue;
            int who=entry.I("Seat");
            if(n!=expected++ || entry.I("Turn")!=turn || who<0 || who>=seats)return false;
            if(n==a || n==b){
                if(who!=seat || entry.GetRawText()!=(n==a?pre:post).GetRawText())return false;
            }else if(who==seat)return false;
        }
        return expected==(long)b+1;
    }

    // A constant row count does not establish continuity. Match the actual
    // retained own roster by tile and GUID, regardless of enumeration order.
    // The conversion site and the one other row have distinct roles. Their
    // changes are observations, never a causal or payment claim.
    static bool RetainedFaithWindow(FaithSide left,FaithSide right,int site,string built,
        Dictionary<int,FaithCell> prior,Dictionary<int,FaithCell> now)
    {
        var a=left.Meters;var b=right.Meters;
        if(left.Frame<0 || right.Frame<=left.Frame || left.Observation<1 ||
           right.Observation<=left.Observation || left.AsOfRevision<0 || right.AsOfRevision<0 ||
           !PublishedAt(left.SimulationFrame,left.Frame) || !PublishedAt(right.SimulationFrame,right.Frame) ||
           a.Rows is <2 or >4096 || a.Rows!=b.Rows || a.Rows!=prior.Count || b.Rows!=now.Count ||
           a.Field<0 || a.Field!=a.Total || a.Field!=a.Districts || b.Field!=a.Field ||
           b.Districts!=b.Total || b.Field==b.Total || b.Total<0 || !prior.ContainsKey(site) || site<0 ||
           !MemoryName(built) || !built.StartsWith("Extension_",StringComparison.Ordinal))return false;
        int changes=0;decimal sumA=0,sumB=0;
        var ids=new HashSet<ulong>();
        foreach(var (tile,was) in prior){
            if(tile<0 || !now.TryGetValue(tile,out var next) || was.Id==0 || !ids.Add(was.Id) || next.Id!=was.Id ||
               !MemoryName(was.Kind) || !MemoryName(next.Kind) || was.Amount is <0 or >=int.MaxValue ||
               next.Amount is <0 or >=int.MaxValue)return false;
            if(tile==site){
                if(was.Kind!="Exploitation" || next.Kind!=built || next.Amount!=was.Amount)return false;
            }else{
                if(next.Kind!=was.Kind)return false;
                if(next.Amount!=was.Amount)changes++;
            }
            sumA+=was.Amount;sumB+=next.Amount;
        }
        return changes==1 && sumA==a.Districts && sumB==b.Districts;
    }
}
