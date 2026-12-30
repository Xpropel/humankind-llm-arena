using HumankindArena.Contracts;
using System.Globalization;

namespace HumankindArena.CliHost;

/// <summary>Display identity only for repeated items in a complete current city queue.</summary>
public sealed class RepeatedQueueRows
{
    private readonly Dictionary<int,ulong> ids=new();
    private RepeatedQueueRows(){}
    internal bool DistinctItemsVerified { get; private set; }

    public string Tag(int index)=>ids.TryGetValue(index,out ulong id)
        ?" | RowId="+id.ToString(CultureInfo.InvariantCulture):"";

    public string Hint => ids.Count==0?"":" Repeated names carry read-only RowId values. Use current 0-based [n] positions for index or from/to. Recheck positions after an edit.";

    // The wire identity binds tile indices. On current bridges verify the displayed
    // coordinates as well before accepting an index edit of a repeated item.
    public static bool CanIndex(EmpireCompleteHumanView view,ulong id)
    {
        if(!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))return true;
        if(id==0 || view.Settlements==null ||
            view.Settlements.Where(x=>x?.SettlementGuid==id).Take(2).ToArray() is not [var city] ||
            city.ConstructionQueue==null || city.ConstructionQueue.Any(x=>x==null))return false;
        if(city.Status!="City" || !city.ConstructionQueue.GroupBy(x=>x.DefinitionName,StringComparer.Ordinal).Any(g=>g.Count()>1))
            return true;
        return From(view,city).ids.Count>0;
    }

    public static RepeatedQueueRows From(EmpireCompleteHumanView? view,SettlementCompleteState? city)
    {
        var empty=new RepeatedQueueRows();
        if(view?.Meta is not {SandboxFrame:>=0,Turn:>0,EmpireIndex:>=0,WorldWidth:>0,WorldHeight:>0} m ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ||
            view.UnavailableSections is not {Count:0} || view.Settlements==null ||
            city is not {Status:"City",SettlementGuid:>0} || city.ConstructionQueue is not {Count:>0} rows ||
            view.Settlements.Where(x=>x?.SettlementGuid==city.SettlementGuid).Take(2).ToArray() is not [var owner] ||
            !ReferenceEquals(owner,city) || city.ObservedConstructionQueueLength!=rows.Count ||
            rows.Any(x=>x==null || x.ConstructionId==0 || string.IsNullOrWhiteSpace(x.DefinitionName) ||
                x.DefinitionName.Any(char.IsControl)) ||
            rows.Select(x=>x.ConstructionId).Distinct().Count()!=rows.Count ||
            !rows.Select(x=>x.QueueIndex).SequenceEqual(Enumerable.Range(0,rows.Count)))return empty;
        var sites=new HashSet<int>();
        foreach(var q in rows){
            if(q.TargetTileIndex==-1 && q.TargetColumn==-1 && q.TargetRow==-1)continue;
            if(q.TargetColumn<0 || q.TargetColumn>=m.WorldWidth || q.TargetRow<0 || q.TargetRow>=m.WorldHeight ||
                q.TargetTileIndex!=(long)q.TargetRow*m.WorldWidth+q.TargetColumn || !sites.Add(q.TargetTileIndex))return empty;
        }
        var result=new RepeatedQueueRows();
        foreach(var group in rows.GroupBy(q=>q.DefinitionName,StringComparer.Ordinal).Where(g=>g.Count()>1)){
            foreach(var row in group)result.ids.Add(row.QueueIndex,row.ConstructionId);
        }
        result.DistinctItemsVerified=result.ids.Count==0 &&
            rows.Select(q=>q.DefinitionName).Distinct(StringComparer.OrdinalIgnoreCase).Count()==rows.Count;
        return result;
    }
}
