using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static string QueuedNotice(string actor)=>$"SUCCESS: Approach queued for army {actor}. Combat has not been verified.";
    // Accept only the exact two observations that accompany this order.
    // Do not recover a missing destination from a later battle roster.
    static bool ApproachFeedback(string text,string actor,J prior,J current,J pre,J post,int seat,int tile)
    {
        int from=pre.I("SandboxFrame"),to=post.I("SandboxFrame");
        int width=pre.I("WorldWidth"),height=pre.I("WorldHeight");
        if(from<0 || to<=from || pre.I("EmpireIndex")!=seat || post.I("EmpireIndex")!=seat ||
            width!=post.I("WorldWidth") || height!=post.I("WorldHeight") ||
            string.IsNullOrWhiteSpace(pre.S("GameId")) || pre.S("GameId")!=post.S("GameId") ||
            string.IsNullOrWhiteSpace(pre.S("LoadId")) || pre.S("LoadId")!=post.S("LoadId") ||
            actor!=ArmyMark(prior).Id || current.At("OwnCondition.IsLockedByBattle").ValueKind!=JsonValueKind.False ||
            !RouteRecorded(prior,current,tile,seat,width,height))return false;
        var a=ArmyMark(prior);var b=ArmyMark(current);
        string path=$"Own position F{from} ({a.X},{a.Y}) -> F{to} ({b.X},{b.Y}), ordered destination ({tile%width},{tile/width}).";
        return text.Replace("\r\n","\n")==QueuedNotice(actor)+"\n"+path+" Route active. Check the next battle alert before issuing another attack.";
    }
    static void ApproachReplyControls(Action<bool,string> check,Func<J,Action<System.Text.Json.Nodes.JsonNode>,J> Change)
    {
        var first=JsonSerializer.SerializeToElement(new{ArmyGuid=2768,OwnerEmpireIndex=0,Column=24,Row=12,TileIndex=936});
        var last=JsonSerializer.SerializeToElement(new{ArmyGuid=2768,OwnerEmpireIndex=0,Column=25,Row=12,TileIndex=937,GoToDestinationTileIndex=786,
            OwnCondition=new{HasGoToAction=true,IsLockedByBattle=false}});
        var left=JsonSerializer.SerializeToElement(new{GameId="game",LoadId="load",EmpireIndex=0,SandboxFrame=76,WorldWidth=76,WorldHeight=43});
        var right=Change(left,n=>n["SandboxFrame"]=81);
        const string full="SUCCESS: Approach queued for army 2768. Combat has not been verified.\nOwn position F76 (24,12) -> F81 (25,12), ordered destination (26,10). Route active. Check the next battle alert before issuing another attack.";
        bool Verify(string msg,J finish,J meta)=>ApproachFeedback(msg,"2768",first,finish,left,meta,0,786);
        check(Verify(full,last,right) && Verify(full.Replace("\n","\r\n"),last,right) &&
            !Verify(full.Split('\n')[0],last,right) && !Verify(full+"\nCombat verified.",last,right),"12.position-required-for-detailed-approach");
        check(new[]{"2768","F76","F81","24,12","25,12","26,10","Route active."}.All(s=>!Verify(full.Replace(s,"X"),last,right)),
            "12.delivered-route-frames-and-coordinates");
        check(!Verify(full,Change(last,n=>n["TileIndex"]=936),right) &&
            !Verify(full,Change(last,n=>n["GoToDestinationTileIndex"]=785),right) &&
            !Verify(full,Change(last,n=>n["OwnCondition"]!["HasGoToAction"]=false),right) &&
            !Verify(full,Change(last,n=>n["OwnCondition"]!["IsLockedByBattle"]=true),right),"12.route-endpoint-and-activity");
        check(!Verify(full,last,Change(right,n=>n["SandboxFrame"]=80)) && !Verify(full,last,Change(right,n=>n["LoadId"]="old")) &&
            !Verify(full,last,Change(right,n=>n["GameId"]="old")) && !Verify(full,last,Change(right,n=>n["EmpireIndex"]=1)) &&
            !Verify(full,last,Change(right,n=>n["WorldWidth"]=72)),"12.approach-same-run");
    }
}
