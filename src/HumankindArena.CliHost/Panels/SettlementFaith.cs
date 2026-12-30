using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // The city property and the current district rows can update at
    // different times. A count of built districts is not a row count.
    public static decimal? ListedDistrictFaith(SettlementCompleteState city)
    {
        if(city is not {Status:"City",SettlementGuid:>0,Districts:{Count:>0} rows})return null;
        var tiles=new HashSet<int>();var guids=new HashSet<ulong>();var coords=new HashSet<(int,int)>();
        decimal sum=0;
        foreach(var row in rows)
        {
            if(row==null || row.DistrictGuid==0 || row.TileIndex<0 || row.Column<0 || row.Row<0 ||
                !guids.Add(row.DistrictGuid) || !tiles.Add(row.TileIndex) || !coords.Add((row.Column,row.Row)) ||
                CityReadings.Value(null,row.Yields?.Faith) is not decimal value ||
                value is <=-2147483648m or >=2147483647m)return null;
            sum+=value;
        }
        return sum;
    }

    internal static string FormatSettlementFaith(SettlementCompleteState s)
    {
        var m=s.LiveMeasures;
        string Rate(decimal? n)=>CityReadings.Text(n,"+0.###;-0.###;0")+"/t";
        var total=CityReadings.Value(m?.SumOfFaithInSettlementExact,m?.SumOfFaithInSettlement);
        var aggregate=CityReadings.Faith(s);
        string faith=$"Faith=`{Rate(total)}` (city total), FaithNetFromDistricts=`{Rate(aggregate)}` (city field)";
        if(ListedDistrictFaith(s) is decimal sum)
        {
            faith+=$", shown district rows ({s.Districts.Count}) sum=`{Rate(sum)}`";
            if(aggregate.HasValue && aggregate.Value!=sum)
                faith+=" [City field differs from the shown rows. Keep the city total separate.]";
        }
        if(m?.FollowerCount is float followers)faith+=$", StateReligionFollowers=`{followers:0.###}`";
        return faith;
    }
}
