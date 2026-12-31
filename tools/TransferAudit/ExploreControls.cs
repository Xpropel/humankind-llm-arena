using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;
internal sealed partial class Trial
{
    static void ExplorerControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Data(object value)=>JsonSerializer.SerializeToElement(value);
        var now=DateTimeOffset.UnixEpoch.AddDays(8);
        var ticket=Data(new{ActionId="unit",ActionType="toggle_auto_explore",OrderType="OrderToggleAutoExplore",
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,Succeeded=true,IsTimeout=false,
            FailureCode="",EngineFailureFlags=Array.Empty<string>()});
        var args=Data(new{armyId="693",enabled=true});
        var p=Data(new{armyGuid="693",enabled="true"});
        J Page(bool after)=>Data(new{
            Meta=new{Turn=11,SandboxFrame=after?217:214,SeatObservationSequence=after?60:59,
                CapturedAtUtc=after?now.AddSeconds(1):now,EmpireIndex=2,NumberOfMajorEmpires=4,GameId="g",LoadId="l",
                WorldWidth=76,WorldHeight=43,BridgeVersion="0.6.20",IsAlive=true},
            Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{new{TileIndex=878,Column=42,Row=11,TerritoryIndex=40,VisibilityState="LiveVisible"}}},
            UnavailableSections=Array.Empty<string>(),
            Military=new{OwnArmies=new[]{new{ArmyGuid=693,OwnerEmpireIndex=2,IsAutoExplore=after,Column=42,Row=11,TileIndex=878,TerritoryIndex=40,
                UnitsTotalCount=2,Units=new[]{new{UnitGuid=694},new{UnitGuid=733}},OwnCondition=new{AwakeState="Awake"}}}}});
        object Side(bool after)=>new{UnavailableSections=Array.Empty<string>(),
            Selections=new[]{new{ActionId="unit",OwnExploration=new{ArmyGuid=693,IsAutoExplore=after,AwakeState="Awake"}}}};
        var tool=Data(new{Turn=11,EmpireIndex=2,ToolName="auto_explore",Succeeded=true,VerifiedActions=1,OrderRows=1,
            Observation=new{GameId="g",LoadId="l",Turn=11,EmpireIndex=2,InputFrame=214,ReturnedFrame=217,
                ActionIds=new[]{"unit"},Input=Side(false),Returned=Side(true)},
            Delivery=new{InputFrame=214,ReturnedFrame=217,InputObservation=59,ReturnedObservation=60,
                InputCapturedAtUtc=now,ReturnedCapturedAtUtc=now.AddSeconds(1)}});
        var w=new ActionWitness(11,2,0,11,217,"toggle_auto_explore","OrderToggleAutoExplore",p,args,Page(false),Page(true),"",null){Primary=ticket};
        check(Exploration(w)!=null,"65.explore-flag");
        var state=Exploration(w)!.Value;var a=state.Before;var b=state.After;
        check(ExploreEcho(w,tool,a,b),"65.explore-bound");
        ExploreRouteControls(check,edit,w,tool);
        ClosingExploreControls(check,edit,w,tool);
        check(ExploreBody(a,b,false)=="SUCCESS: Army `693` AutoExplore=`True` @ `(42,11)` Terr#40." &&
            ExploreBody(a,b,true).EndsWith("Setting False -> True (F214 -> F217). No displacement observed between these readings. This confirms the setting only. Check movement separately."),
            "65.explore-receipt");
        JsonNode Army(JsonNode n)=>n["Military"]!["OwnArmies"]![0]!;
        foreach(var (name,mut) in new (string,Action<JsonNode>)[]{
            ("owner",n=>Army(n)["OwnerEmpireIndex"]=1),("actor",n=>Army(n)["ArmyGuid"]=695),
            ("members",n=>Army(n)["Units"]![1]!["UnitGuid"]=694),("flag",n=>Army(n)["IsAutoExplore"]=false),
            ("text",n=>Army(n)["IsAutoExplore"]="true"),("tile",n=>Army(n)["Column"]=45),
            ("region",n=>Army(n)["TerritoryIndex"]=41),("fog",n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged"),
            ("duplicate",n=>n["Military"]!["OwnArmies"]!.AsArray().Add(Army(n).DeepClone())),
            ("stamp",n=>n["Meta"]!["SeatObservationSequence"]=59),("clock",n=>n["Meta"]!["CapturedAtUtc"]=now),
            ("load",n=>n["Meta"]!["LoadId"]="new"),("game",n=>n["Meta"]!["GameId"]="other"),
            ("slot",n=>n["Meta"]!["EmpireIndex"]=1),("tick",n=>n["Meta"]!["SandboxFrame"]=218)}){
            check(Exploration(w with{After=edit(w.After,mut)})==null,"65.wrong-"+name);
        }
        foreach(var (name,mut) in new (string,Action<JsonNode>)[]{
            ("setting",n=>n["Observation"]!["Returned"]!["Selections"]![0]!["OwnExploration"]!["IsAutoExplore"]=false),
            ("missing",n=>n["Observation"]!["Input"]!["Selections"]![0]!["OwnExploration"]!["IsAutoExplore"]=null),
            ("link",n=>n["Observation"]!["ActionIds"]![0]="other"),("frame",n=>n["Delivery"]!["InputFrame"]=212),
            ("time",n=>n["Delivery"]!["InputCapturedAtUtc"]=now.AddMilliseconds(-1)),
            ("wrong-seat",n=>n["EmpireIndex"]=1),("two",n=>n["VerifiedActions"]=2)})
            check(!ExploreEcho(w,edit(tool,mut),a,b),"65.wrong-echo-"+name);
        check(Exploration(w with{Args=edit(args,n=>n["enabled"]=false)})==null &&
            Exploration(w with{Parameters=edit(p,n=>n["armyGuid"]="0693")})==null &&
            Exploration(w with{Primary=edit(ticket,n=>n["PostOrderResponseValue"]=0)})==null,"65.wrong-intent");
        SimulationWitness Scope(bool on){
            int f=on?217:214;
            return new(11,2,f,76,43,1000,Data(new{Seat=2,Frame=f+1,ExploreReadback=1,Armies=new[]{
                new{Id=693,Column=42,Row=11,Units=new[]{694,733},Flags=new{AutoExplore=on,Awake="Awake"}}}}),"x");
        }
        var l=Scope(false);var r=Scope(true);
        Check[] proof=[new("GameEffect",11,2,11,217,"ExplorerStateChange","Match","yes","yes")];
        check(ExploreTarget(w,l,r,proof).State=="Match" && ExploreTarget(w,l,r,[]).State=="Unavailable" &&
            ExploreTarget(w,l,r with{Frame=218},proof).State=="Unavailable","65.explore-witness");
        foreach(var (key,change,verdict) in new (string,Action<JsonNode>,string)[]{
            ("flag",n=>n["Armies"]![0]!["Flags"]!["AutoExplore"]=false,"Mismatch"),
            ("awake",n=>n["Armies"]![0]!["Flags"]!["Awake"]="Sleep","Mismatch"),
            ("roster",n=>n["Armies"]![0]!["Units"]![0]=0,"Mismatch"),
            ("area",n=>n["Armies"]![0]!["Column"]=0,"Mismatch"),
            ("lost",n=>n["Armies"]![0]!.AsObject().Remove("Flags"),"Unavailable"),
            ("channel",n=>n.AsObject().Remove("ExploreReadback"),"Unavailable")})
            check(ExploreTarget(w,l,r with{Actual=edit(r.Actual,change)},proof).State==verdict,"65.sim-"+key);
    }
}
