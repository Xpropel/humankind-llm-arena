using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void ForecastControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        int n=0;
        void Test(bool ok)=>check(ok,"114.forecast."+(++n));
        J To(object o)=>JsonSerializer.SerializeToElement(o);
        const long seen=4_294_967_334L;
        const string stamp="2026-12-01T10:00:01Z";
        var meta=new{GameId="game",LoadId="load",WorldWidth=10,WorldHeight=5,EmpireIndex=2,Turn=8,SandboxFrame=65,
            IsAlive=true,SeatObservationSequence=seen,CapturedAtUtc=stamp};
        var actor=new{ArmyGuid=77,OwnerEmpireIndex=2,TileIndex=0,Column=0,Row=0,CanLostAtSea=true,OwnCondition=new{HasGoToAction=true},
            GoToDestinationTileIndex=6,Units=new[]{new{IsEmbarked=true}},LostAtSeaDamageRatio=0.125,TurnsBeforeDyingInDeepWater=2};
        var v=To(new{Meta=meta,UnavailableSections=Array.Empty<string>(),Military=new{OwnArmies=new[]{actor}},
            Map=new{HexTilesIncluded=true,ExploredHexTiles=Enumerable.Range(0,7).Select(i=>new{TileIndex=i,Column=i,Row=0,
                VisibilityState="LiveVisible",IsWater=true,MovementType=i==0?"ShallowWater":"DeepWater",TerrainType="Other"})}});
        string scope=Digest(Digest("game")+Digest("load"));
        var m=To(new{Positions=new[]{new{Observation=seen,CapturedAtUtc=stamp,Frame=65,Tile=0}},Army=77,
            Target=6,Horizon=2,Selection=Digest("args"),Order=Digest("move"),Scope=scope});
        var p=To(new{Viewer=2,Turn=8,Frame=65,Width=10,Height=5,Army=77,Origin=0,Destination=6,Horizon=2,
            Scope=scope,ArgumentsSha256=Digest("args"),State="Confirmed",AStar=true,Direct=false,
            Steps=Enumerable.Range(1,6).Select(i=>new{Tile=i,Index=i<=3?1:2,Cost=0.2,NativeScale=true,FlagsDigest=Digest("None")})});
        string line=("**[DEEP WATER / LOST_AT_SEA GOTO WARNING: Active @MultiTurnGoTo=(6,0)@ crosses @6@ explored @DeepWater@ hex(es) "+
            "[(1,0), (2,0), (3,0), (4,0), (5,0), ...] while @CanLostAtSea=True@. Ending a turn on @DeepWater@ can put this army at risk of "+
            "@LostAtSea@ damage (Current transport reports CanLostAtSea=True, engine deep-water countdown=2t remaining, attrition=12.5% max-HP per turn when LostAtSea). "+
            "Preview the route with @map_route(armyId=\"77\", x=6, y=0, maxTurns=<positive integer>)@. A preview sends no order. "+
            "To request cancellation use @army_upkeep(op=\"cancel_move\", armyId=\"77\")@.]**").Replace('@',(char)96);
        string body="SUCCESS: Army moved.\nObserved army 77 positions in T8 (sampled).\n"+line;
        J Ticket(J x,string banner)=>To(new{Observation=seen,CapturedAtUtc=stamp,Order=Digest("move"),BannerSha256=Digest(banner),
            PathSha256=Digest(JsonSerializer.Serialize(x)),Preview=x,DeepTiles=new[]{1,2,3,4,5,6}});
        var ticket=Ticket(p,line);
        Test(ForecastCells(v,m,ticket,body));
        Test(ForecastCells(v,m,ticket,body.Replace("\n","\r\n")));
        JsonNode Army(JsonNode x)=>x["Military"]!["OwnArmies"]![0]!;
        JsonNode Cell(JsonNode x)=>x["Map"]!["ExploredHexTiles"]![1]!;
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Meta"]!["WorldSeed"]=1,x=>x["Meta"]!["GameId"]="earlier",x=>x["Meta"]!["LoadId"]="later",
            x=>x["Meta"]!["SandboxFrame"]=63,x=>x["Meta"]!["SeatObservationSequence"]=1,x=>x["Meta"]!["IsAlive"]=false,
            x=>x["Meta"]!["EmpireIndex"]=3,x=>x["UnavailableSections"]=new JsonArray("Map"),
            x=>Army(x)["TileIndex"]=1,x=>Army(x)["OwnerEmpireIndex"]=1,x=>Army(x)["CanLostAtSea"]=false,
            x=>Army(x)["OwnCondition"]!["HasGoToAction"]=false,x=>Army(x)["GoToDestinationTileIndex"]=7,
            x=>Army(x)["Units"]![0]!["IsEmbarked"]=false,x=>Army(x)["TurnsBeforeDyingInDeepWater"]=4,
            x=>Army(x)["LostAtSeaDamageRatio"]=0,x=>Army(x)["LostAtSeaDamageRatio"]=-1,
            x=>x["Military"]!["OwnArmies"]!.AsArray().Add(Army(x).DeepClone()),x=>Cell(x)["IsWater"]=false,
            x=>Cell(x)["MovementType"]="Land",x=>Cell(x)["Row"]=2,x=>Cell(x)["VisibilityState"]="ExploredFogged",
            x=>x["Map"]!["ExploredHexTiles"]!.AsArray().Add(Cell(x).DeepClone())})
            Test(!ForecastCells(edit(v,change),m,ticket,body));
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Turn"]=7,x=>x["Frame"]=64,x=>x["Viewer"]=0,x=>x["Scope"]=Digest("other"),x=>x["Army"]=81,
            x=>x["Origin"]=1,x=>x["Destination"]=5,x=>x["Horizon"]=4,x=>x["State"]="Fail",x=>x["Direct"]=true,x=>x["Via"]=6,
            x=>x["Steps"]![4]!["Index"]=1,x=>x["Steps"]![3]!["Tile"]=18,x=>x["Steps"]![3]!["FlagsDigest"]="abc",
            x=>x["Steps"]![3]!["Cost"]=null,x=>x["Steps"]![5]!["Tile"]=5,x=>x["ArgumentsSha256"]=null})
            Test(!ForecastCells(v,m,Ticket(edit(p,change),line),body));
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Observation"]=1,x=>x["Order"]="other",x=>x["CapturedAtUtc"]="2026-12-01T10:00:02Z",
            x=>x["BannerSha256"]="",x=>x["PathSha256"]="wrong",x=>x["DeepTiles"]![5]=5,x=>x["Preview"]!["Steps"]![0]!["Cost"]=0.3})
            Test(!ForecastCells(v,m,edit(ticket,change),body));
        foreach(string token in new[]{"(5,0)","(6,0)","...","cancel_move","12.5%","armyId=\"77\"","2t","A preview sends no order."}){
            string changed=line.Replace(token,"other");
            Test(!ForecastCells(v,m,Ticket(p,changed),body.Replace(line,changed)));
        }
        Test(!ForecastCells(v,m,ticket,body+"\n"+line));
        Test(!ForecastCells(v,m,ticket,body.Replace("\n"+line,"\nextra\n"+line)));
        Test(!ForecastCells(v,edit(m,x=>x["Order"]=Digest("different")),ticket,body));
    }
}