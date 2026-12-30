using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void ContinuationControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        J Frame(bool post)=>Data(new{Meta=new{GameId="g",LoadId="l",Turn=10,EmpireIndex=0,IsAlive=true,
            SeatObservationSequence=post?12:11,SandboxFrame=post?275:259,WorldWidth=76,WorldHeight=43,BridgeVersion="0.6.20"},
            UnavailableSections=Array.Empty<string>(),Military=new{OwnArmies=new[]{new{ArmyGuid=687,OwnerEmpireIndex=0,
                TileIndex=post?2428:2432,Column=post?72:0,Row=post?31:32,GoToDestinationTileIndex=2045,State="Idle",
                OwnCondition=new{HasGoToAction=true,CanFurtherGoToAction=!post,OwnRosterVerified=true},UnitsTotalCount=1,
                Units=new[]{new{UnitGuid=688,MovementRatio=post?0:1,MovementRatioExact=post?0:1}}}}}});
        J t=Data(new{ActionType="further_actions",ActionId="a",OrderType="OrderFurtherActions",Succeeded=true,
            IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
        var w=new ActionWitness(10,0,1,9,275,"further_actions","OrderFurtherActions",Data(new{armyIds="687",origins="2432"}),
            Data(new{op="continue_routes",armyIds="687"}),Frame(false),Frame(true),"",null){Primary=t};
        bool Bound(ActionWitness x)=>Continuations(x)!=null;
        var rows=Continuations(w)!;
        check(rows is [{Id:"687",X:69,Y:26,Active:true,Spent:true,AtSite:false}],"49.same-route");
        foreach(var (k,mut) in new (string,Action<JsonNode>)[]{
            ("turn",n=>n["Meta"]!["Turn"]=11),("scope",n=>n["Meta"]!["GameId"]="k"),("clock",n=>n["Meta"]!["SeatObservationSequence"]=8),
            ("target",n=>n["Military"]!["OwnArmies"]![0]!["GoToDestinationTileIndex"]=2046),
            ("member",n=>n["Military"]!["OwnArmies"]![0]!["Units"]![0]!["UnitGuid"]=689),
            ("size",n=>n["Military"]!["OwnArmies"]![0]!["UnitsTotalCount"]=2),
            ("owner",n=>n["Military"]!["OwnArmies"]![0]!["OwnerEmpireIndex"]=2),
            ("tile",n=>n["Military"]!["OwnArmies"]![0]!["TileIndex"]=2429),
            ("flag",n=>n["Military"]!["OwnArmies"]![0]!["OwnCondition"]!["CanFurtherGoToAction"]=null),
            ("identity",n=>n["Military"]!["OwnArmies"]![0]!["OwnCondition"]!["OwnRosterVerified"]=false)})
            check(!Bound(w with{After=edit(w.After,mut)}),"49.route-"+k);
        check(!Bound(w with{Args=edit(w.Args,n=>n["armyIds"]="698")}) &&
            !Bound(w with{Parameters=edit(w.Parameters,n=>n["origins"]="2428")}) &&
            !Bound(w with{Primary=edit(t,n=>n["OrderResponse"]="Invalid")}),"49.correct-command");
        const string header="SUCCESS: The selected routes advanced or ended for 687. No end-turn order was submitted.";
        const string full=header+"\nOwn routes F259 -> F275 | armyId=687 (0,32) -> (72,31), destination (69,26). "+
            "Route still active, destination not reached. All units have 0 movement left.";
        check(ContinuationText(header,259,275,rows)==null && ContinuationText(full,259,275,rows)==true,"49.generic-and-detailed");
        foreach(string s in new[]{"687","(0,32)","(72,31)","destination (69,26)","F259","F275","not reached","0 movement"})
            check(ContinuationText(full.Replace(s,"X"),259,275,rows)==false,"49.body-"+s);
        var end=edit(w.After,n=>{var army=n["Military"]!["OwnArmies"]![0]!;army["OwnCondition"]!["HasGoToAction"]=false;
            army["GoToDestinationTileIndex"]=null;});
        check(Continuations(w with{After=end}) is [{Active:false,AtSite:false}],"49.ended-away");
        var arrival=edit(end,n=>{var army=n["Military"]!["OwnArmies"]![0]!;army["TileIndex"]=2045;army["Column"]=69;army["Row"]=26;});
        check(Continuations(w with{After=arrival}) is [{Active:false,AtSite:true}],"49.ended-arrival");
        SimulationWitness Native(bool post){
            int f=post?275:259;
            var actual=Data(new{Seat=0,Frame=f+1,TravelReadback=1,Travel=new[]{new{Id=687,Viewer=0,Column=post?72:0,Row=post?31:32,
                Active=true,Destination=2045,Units=new[]{new{Id=688,Movement=post?0:1000}}}}});
            return new(10,0,f,76,43,1000,actual,"test");
        }
        var l=Native(false);var r=Native(true);
        check(ContinuationTarget(w,l,r).State=="Match" && ContinuationTarget(w,l,r with{Frame=274}).State=="Unavailable","49.native");
        foreach(var (k,mut) in new (string,Action<JsonNode>)[]{
            ("id",n=>n["Travel"]![0]!["Units"]![0]!["Id"]=689),("mp",n=>n["Travel"]![0]!["Units"]![0]!["Movement"]=1000),
            ("seen",n=>n["Travel"]![0]!["Viewer"]=3),("dst",n=>n["Travel"]![0]!["Destination"]=2032),
            ("active",n=>n["Travel"]![0]!["Active"]=false),("pos",n=>n["Travel"]![0]!["Row"]=32)})
            check(ContinuationTarget(w,l,r with{Actual=edit(r.Actual,mut)}).State=="Mismatch","49.native-"+k);
    }
}
