using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static byte[]? VerifiedDetection(J player,int frame,int size)
    {
        var detection=player.P("Detection");
        if(!detection.Known() || !PublishedAt(detection.I("ControllerFrame"),frame))return null;
        var known=Convert.FromBase64String(player.S("ExploredMask"));
        var live=Convert.FromBase64String(player.S("VisibleMask"));
        var mask=Convert.FromBase64String(detection.S("Mask"));
        Require(size>0 && mask.Length==(size+7)/8 && known.Length==mask.Length && live.Length==mask.Length,
            "Unbound detection mask");
        int count=0,both=0;
        for(int i=0;i<mask.Length;i++){
            Require((mask[i]&~known[i])==0,"Detection outside exploration");
            count+=System.Numerics.BitOperations.PopCount((uint)mask[i]);
            both+=System.Numerics.BitOperations.PopCount((uint)(mask[i]&live[i]));
        }
        Require(count==detection.I("Count") && both==detection.I("LiveOverlap"),"Detection count mismatch");
        return mask;
    }

    void DetectionDetails(J view,J player,int t,int e,int frame,int size,bool first)
    {
        string stage=first?"NativeDetection":"NativeDetectionRepeat";
        void Fact(string key,string actual,string seen,string? verdict=null)=>
            CheckValue(stage,t,e,0,frame,key,actual,seen,verdict);
        var records=view.At("LateWarTelemetry.OwnStealthIntelSightings");
        if(player.P("StealthRecords").Known() && records.ValueKind==JsonValueKind.Array)
            Fact("OwnSightings",player.P("StealthRecords").Value(),records.GetArrayLength().ToString());
        else Fact("OwnSightings","available","","Unknown");
        var mask=VerifiedDetection(player,frame,size);
        if(mask==null){Fact("Detected","same clock","","NoControllerFrame");return;}
        var total=view.At("Map.DetectedTileCount");
        Fact("Detected",player.At("Detection.Count").Value(),total.Value(),total.Known()?null:"Unknown");
        var live=Convert.FromBase64String(player.S("VisibleMask"));
        int wrong=0;
        foreach(var cell in view.P("Map").List("ExploredHexTiles")){
            int i=cell.I("TileIndex");
            if(i<0 || i>=size){wrong++;continue;}
            int bit=1<<(i%8);
            string correct=(live[i/8]&bit)!=0?"LiveVisible":(mask[i/8]&bit)!=0?"Detected":"ExploredFogged";
            if(cell.S("VisibilityState")!=correct)wrong++;
        }
        Fact("SightModes","0",wrong.ToString());
    }
}