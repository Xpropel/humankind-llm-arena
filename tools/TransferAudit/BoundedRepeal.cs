using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static bool BoundedRepeal(J left,J right,int from,int to,int delta)
    {
        if(from==to || delta is 0 or int.MinValue or int.MaxValue || !HasRows(left,"Sections") || !HasRows(right,"Sections") ||
            left.S("AxisName")=="" || left.S("AxisName")!=right.S("AxisName") || !left.B("IsActive") || !right.B("IsActive"))
            return false;
        var rows=left.List("Sections").ToArray();var other=right.List("Sections").ToArray();
        if(rows.Length is <2 or >128 || rows.Length!=other.Length)return false;
        var identities=new HashSet<(string,int)>();int? min=null,last=null;int hits=0,then=0;
        for(int i=0;i<rows.Length;i++){
            var x=rows[i];var y=other[i];
            if(!UniqueKeys(x) || !UniqueKeys(y) ||
                !x.P("Minimum").TryNumber53(out int lo) || !x.P("Maximum").TryNumber53(out int hi) ||
                lo==int.MinValue || hi==int.MaxValue || lo>hi || last.HasValue && (long)last.Value+1!=lo ||
                !y.P("Minimum").TryNumber53(out int low) || !y.P("Maximum").TryNumber53(out int high) ||
                lo!=low || hi!=high || x.I("SectionIndex")<0 || x.I("SectionIndex")!=y.I("SectionIndex") ||
                string.IsNullOrWhiteSpace(x.S("Orientation")) || x.S("Orientation")!=y.S("Orientation") ||
                !identities.Add((x.S("Orientation"),x.I("SectionIndex"))))return false;
            min??=lo;last=hi;
            bool Fits(J row,int n)=>row.P("Value").TryNumber53(out int k) && n==k && lo<=k && k<=hi &&
                row.I("SectionIndex")==x.I("SectionIndex") && row.S("OrientationName")==x.S("Orientation");
            if(Fits(left,from))hits++;
            if(Fits(right,to))then++;
        }
        long expected=(long)from-delta;
        return hits==1 && then==1 && min<0 && last>0 &&
            (to==min && expected<to || to==last && expected>to);
    }
}
