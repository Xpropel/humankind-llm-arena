using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only compare per-viewer bitsets and report counts. Never copy map contents into model messages.
    static void CompareMasks(J view,int size,J e,Action<string,string,string> compare)
    {
        int w=view.P("Meta").I("WorldWidth"),h=view.P("Meta").I("WorldHeight");
        var known=Convert.FromBase64String(e.S("ExploredMask"));
        var visible=Convert.FromBase64String(e.S("VisibleMask"));
        Require(size>0 && known.Length==(size+7)/8 && visible.Length==known.Length,"Wrong native map size");
        compare("Dimensions",size.ToString(),w>0 && h>0?((long)w*h).ToString():"");
        if((long)w*h!=size || w<1 || h<1)return;
        bool Bit(byte[] b,int n)=>(b[n/8]&(1<<(n%8)))!=0;
        int explored=0,visibleCount=0;
        for(int i=0;i<size;i++){
            if(Bit(known,i))explored++;
            if(Bit(visible,i))visibleCount++;
        }
        Require(explored==e.I("Explored")&&visibleCount==e.I("Visible") &&
            Enumerable.Range(size,known.Length*8-size).All(i=>!Bit(known,i)&&!Bit(visible,i)),"Native mask count conflict");
        var published=new HashSet<int>();
        int leak=0,duplicates=0,badPosition=0,wrongSight=0,invalid=0,covered=0;
        var tiles=view.At("Map.ExploredHexTiles");
        if(tiles.ValueKind!=System.Text.Json.JsonValueKind.Array){compare("Cells","present","");return;}
        foreach(var cell in tiles.EnumerateArray()){
            int i=cell.I("TileIndex");
            if(i<0 || i>=size){invalid++;continue;}
            bool first=published.Add(i);
            if(!first)duplicates++;
            // Keep counting every leaked row. Only distinct known cells cover the explored set.
            if(!Bit(known,i))leak++;
            else if(first)covered++;
            if(cell.I("Column")!=i%w || cell.I("Row")!=i/w)badPosition++;
            if(Bit(visible,i)?cell.S("VisibilityState")!="LiveVisible":cell.S("VisibilityState") is not ("ExploredFogged" or "Detected"))wrongSight++;
        }
        compare("UnexpectedUnexplored","0",leak.ToString());
        compare("WrongVisibility","0",wrongSight.ToString());
        compare("Duplicates","0",duplicates.ToString());
        compare("InvalidMapIndex","0",invalid.ToString());
        compare("InvalidCoords","0",badPosition.ToString());
        compare("OmittedExplored","0",(explored-covered).ToString());
    }
}
