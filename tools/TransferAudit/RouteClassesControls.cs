using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    static void RouteClassControls(Action<bool,string> check)
    {
        // Synthetic observations only, no path or steps are reconstructed.
        J Data(object v)=>JsonSerializer.SerializeToElement(v);
        const int frame=12;
        const string fog="Route withheld outside live sight. Your explored map shows Forest at (1,0). "+
                "Travel time, path, costs and blockers are unknown. "+
                "For the whole army use move_army with armyId=20, x=1, y=0 and an explicit maxTurns. "+
                "The game must return a complete path to that cell. No order sent.";
        const string opaque="Route withheld outside live sight. No current step cost, position or blocker is available.";
        string args=JsonSerializer.Serialize(new{armyId="20",x=1,y=0,maxTurns=2});
        string[] full=["DisclosesSteps","ExploredFog","Army","RequestedTarget","TerrainBinding","Terrain","TerrainOnly"];
        J Actor(byte seen=1,byte known=3)=>Data(new{Seat=2,OwnArmies=new[]{new{Id=20,TileIndex=0}},
            VisibleMask=new[]{seen},ExploredMask=new[]{known}});
        J Ledger(string body)=>Data(new{Turn=7,EmpireIndex=2,Round=4,Succeeded=true,OrderRows=0,
            ArgumentsJson=args,ToolName="map_route",Delivery=new{Schema=1,InputFrame=frame,ReturnedFrame=frame,
                Route=(object?)null,BodyChars=body.Length,BodySha256=Digest(body)}});
        Check[] Facts(string[] fields)=>fields.Select(key=>new Check("RouteInput",7,2,4,frame,"map_route."+key,"Match","",""))
            .Append(new("RouteToPlayer",7,2,4,frame,"Receipt","NoPreviewEvidence","","")).ToArray();
        string Grade(string raw,J? actor=null,string[]? fields=null)=>RouteType(Ledger(raw),raw,null,Facts(fields??full),
            actor??Actor(),2,2);
        var hint=RouteRangeHint("20",2);
        check(Grade(fog)=="ExploredTerrainOnly","route.class.terrain");
        check(Grade(fog+"\n"+hint)=="ExploredTerrainOnly","route.class.range");
        check(Grade(fog+"\n"+RouteRangeHint("21",2))=="RangeHintConflict","route.class.actor");
        check(Grade(fog+"\n"+RouteRangeHint("20",3))=="RangeHintConflict","route.class.horizon");
        check(Grade(fog+"\n"+hint+"\n"+hint)=="RangeHintConflict","route.class.duplicateRange");
        check(Grade(fog,Actor(3,3))!="ExploredTerrainOnly","route.class.live");
        check(Grade(fog,Actor(1,1))!="ExploredTerrainOnly","route.class.unseen");
        check(Grade(fog,fields:full[..^1])!="ExploredTerrainOnly","route.class.incomplete");
        check(Grade(fog+"\nPlayer path status Success.")!="ExploredTerrainOnly","route.class.unexpectedClaim");
        check(Grade(opaque,Actor(1,1),["DisclosesSteps"])=="UnseenNoDetails","route.class.noReveal");
        check(Grade(opaque+"\nOther text",Actor(1,1),["DisclosesSteps"])!="UnseenNoDetails","route.class.additional");
        check(RouteType(Ledger(fog),fog+"!",null,Facts(full),Actor(),2,2)=="UnboundDelivery","route.class.digest");
        check(RouteType(Ledger(fog),fog,"NoFollowingRequest",Facts(full),Actor(),2,2)=="UnboundDelivery","route.class.recipient");
        foreach(string state in new[]{"Pending","LastBatch","TurnClosed","WakeBoundary","RetiredView"})
            check(RouteType(Ledger(fog),"",state,Facts(full),Actor(),2,2)==state,"route.class.scope."+state);
        check(Grade(fog,Actor(5,3))=="UnboundInput" && Grade(fog,Actor(1,131))=="UnboundInput","route.class.visibility");
        var reused=Facts(full);
        reused[0]=reused[0] with{Frame=frame-1};
        check(RouteType(Ledger(fog),fog,null,reused,Actor(),2,2)=="UnboundInput","route.class.crossCall");
    }
}
