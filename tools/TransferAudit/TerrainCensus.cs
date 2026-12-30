using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Keep tile totals apart from other metrics. Thousands of unchanged cells
    // must not drown out one incorrect military or economic observation.
    sealed record TerrainCensus(int Turn,int Seat,int Frame,bool First,int Native,int Player,int Compared,
        int Duplicate,int Missing,int Surplus,int RegionDifferences,int HeightDifferences,int TerrainDifferences,
        int DifferentCells,int[] FirstConflictingIndices);
    readonly List<TerrainCensus> grids=[];
    void CompareTerrain(J view,J player,int t,int e,int frame,int size,bool first)
    {
        string stage=first?"NativeTerrain":"NativeTerrainRepeat";
        var rows=player.P("Terrain");
        var mapped=view.At("Map.ExploredHexTiles");
        if(rows.ValueKind!=JsonValueKind.Array || mapped.ValueKind!=JsonValueKind.Array){
            CheckValue(stage,t,e,0,frame,"TerrainGrid","available","","Missing");return;
        }
        var known=Convert.FromBase64String(player.S("ExploredMask"));
        var byId=new Dictionary<int,J>();
        foreach(var x in rows.EnumerateArray()){
            Require(x.ValueKind==JsonValueKind.Array && x.GetArrayLength()==4 && x[0].TryGetInt32(out int n) &&
                n>=0 && n<size && (known[n/8]&(1<<(n%8)))!=0 && x[1].TryGetInt32(out _) && x[2].TryGetInt32(out _) &&
                x[3].ValueKind==JsonValueKind.String && byId.TryAdd(n,x),"Invalid native terrain row");
        }
        Require(byId.Count==player.I("Explored"),"Missing native terrain");
        int duplicate=0,extra=0,region=0,height=0,terrain=0,compared=0;
        var seen=new HashSet<int>();var bad=new HashSet<int>();
        foreach(var cell in mapped.EnumerateArray()){
            int key=cell.I("TileIndex");
            if(!seen.Add(key)){duplicate++;bad.Add(key);continue;}
            if(!byId.TryGetValue(key,out var row)){extra++;bad.Add(key);continue;}
            compared++;
            if(row[1].D()!=cell.P("TerritoryIndex").D()){region++;bad.Add(key);}
            if(row[2].D()!=cell.P("Elevation").D()){height++;bad.Add(key);}
            if(cell.P("TerrainType").ValueKind!=JsonValueKind.String || row[3].GetString()!=cell.S("TerrainType")){
                terrain++;bad.Add(key);
            }
        }
        foreach(int id in byId.Keys)if(!seen.Contains(id))bad.Add(id);
        grids.Add(new(t,e,frame,first,byId.Count,mapped.GetArrayLength(),compared,duplicate,byId.Count-compared,
            extra,region,height,terrain,bad.Count,bad.Order().Take(8).ToArray()));
        void Count(string key,int errors)=>CheckValue(stage,t,e,0,frame,key,"0",errors.ToString());
        Count("Duplicate",duplicate);Count("Missing",byId.Count-compared);Count("Surplus",extra);
        Count("Regions",region);Count("Heights",height);Count("TerrainTypes",terrain);
    }
}