using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    // Construction IDs survive queue edits; city centers and queued map cells must
    // still refer to the same physical tiles. Non-spatial items use (-1,-1,-1).
    internal static bool ConstructionLocations(EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong id)
    {
        if(id==0 || before?.Meta==null || after?.Meta==null ||
           !PlayerViewBoundary.SameFrameScope(before,after))return false;
        int w=before.Meta.WorldWidth,h=before.Meta.WorldHeight;
        if(w<=0 || h<=0)return false;
        bool Cell(int tile,int x,int y)=>tile>=0 && tile<(long)w*h && x==tile%w && y==tile/w;
        bool Read(EmpireCompleteHumanView v,out int center,out int area)
        {
            center=area=-1;
            var sites=v.Settlements?.Where(c=>c?.SettlementGuid==id).Take(2).ToArray();
            if(sites is not [var city] || !Cell(city.TileIndex,city.Column,city.Row) ||
                city.MainTerritoryIndex<0 || city.ConstructionQueue==null)return false;
            center=city.TileIndex;area=city.MainTerritoryIndex;
            foreach(var row in city.ConstructionQueue)
            {
                if(row==null)return false;
                if(row.TargetTileIndex==-1 && row.TargetColumn==-1 && row.TargetRow==-1)continue;
                if(!Cell(row.TargetTileIndex,row.TargetColumn,row.TargetRow))return false;
            }
            return true;
        }
        return Read(before,out int tile,out int region) && Read(after,out int next,out int nextRegion) &&
               tile==next && region==nextRegion;
    }
}
