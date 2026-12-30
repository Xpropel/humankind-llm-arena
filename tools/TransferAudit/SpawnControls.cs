using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void SpawnControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> change)
    {
        int n=0;
        void Test(bool result)=>verify(result,"spawn endpoints "+(++n));
        const string type="change_unit_spawn_position",order="OrderChangeUnitSpawnPosition";
        var start=DateTimeOffset.UnixEpoch.AddDays(2);
        static J Data(object x)=>JsonSerializer.SerializeToElement(x);
        J View(bool second){
            int x=second?2:1,y=second?3:1,tile=y*8+x;
            return Data(new{
                Meta=new{EmpireIndex=1,EmpireGuid=22,NumberOfMajorEmpires=4,Turn=4,IsAlive=true,BridgeVersion="0.6.20",
                    GameId="city",LoadId="next",WorldWidth=8,WorldHeight=6,WorldWrap=true,SeatObservationSequence=second?9:8,
                    SandboxFrame=second?25:22,CapturedAtUtc=start.AddSeconds(second?8:4)},
                UnavailableSections=Array.Empty<string>(),
                Settlements=new[]{new{SettlementGuid=37,Status="City",Column=1,Row=1,TileIndex=9,
                    UnitSpawnSlots=new[]{new{UnitSpawnType="Land",HasSpawnPoint=true,IsSelected=true,Column=x,Row=y,
                        TileIndex=tile,BuildAvailabilityKnown=true,HasAvailableUnitToBuild=true}},
                    AvailableSpawns=new[]{new{UnitSpawnType="Land",Column=1,Row=1,TileIndex=9,IsSelected=!second,CanSelectNow=true,FailureFlags="None"},
                        new{UnitSpawnType="Land",Column=2,Row=3,TileIndex=26,IsSelected=second,CanSelectNow=true,FailureFlags="None"}}}},
                Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{
                        new{Column=x,Row=y,TileIndex=tile,VisibilityState="LiveVisible",TerritoryIndex=6}},
                    ExploredTerritories=new[]{new{TerritoryIndex=6,SettlementGuid=37,OwnerEmpireIndex=1}}}});
        }
        var w=new ActionWitness(4,1,1,7,25,type,order,Data(new{settlementGuid="37",spawnType="Land",tileIndex="26"}),
            Data(new{cityId="37",spawnType="Land",x=2,y=3}),View(false),View(true),"",null){
                Primary=Data(new{ActionId="token1",ActionType=type,OrderType=order,OutcomeKind=1,Succeeded=true,
                    IsTimeout=false,FailureCode="",EngineFailureFlags=Array.Empty<string>(),OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1})};
        var d=SpawnChange(w);
        Test(d!=null && d.First.Tile==9 && d.Last.Tile==26);
        bool Confirm(ActionWitness x)=>SpawnChange(x)!=null;
        Test(!Confirm(w with {Kind="buyout_construction"}));Test(!Confirm(w with {Order="OrderGoTo"}));
        Test(!Confirm(w with {T=3}));Test(!Confirm(w with {Seat=0}));Test(!Confirm(w with {Frame=22}));
        Test(!Confirm(w with {Before=w.After}));Test(!Confirm(w with {After=w.Before}));
        Test(!Confirm(w with {Primary=change(w.Primary,j=>j["IsTimeout"]=true)}));
        Test(!Confirm(w with {Args=change(w.Args,j=>j["x"]=3)}));
        Test(!Confirm(w with {Args=change(w.Args,j=>j["cityId"]="38")}));
        Test(!Confirm(w with {Args=change(w.Args,j=>j["y"]="3")}));
        Test(!Confirm(w with {Args=change(w.Args,j=>j["spawnType"]="Air")}));
        Test(!Confirm(w with {Parameters=change(w.Parameters,j=>j["tileIndex"]="9")}));
        foreach(bool after in new[]{true,false}){
            foreach(var alter in new Action<JsonNode>[]{
                j=>j["Meta"]!["EmpireIndex"]=3,j=>j["Meta"]!["WorldSeed"]=11,j=>j["Meta"]!["LoadId"]="other",
                j=>j["Meta"]!["Turn"]=3,j=>j["Meta"]!["WorldWidth"]=9,j=>j["UnavailableSections"]!.AsArray().Add("Map"),
                j=>j["Settlements"]!.AsArray().Add(j["Settlements"]![0]!.DeepClone()),
                j=>j["Settlements"]![0]!["Status"]="Outpost",j=>j["Settlements"]![0]!["Row"]=2,
                j=>j["Settlements"]![0]!["UnitSpawnSlots"]![0]!["Column"]=4,
                j=>j["Settlements"]![0]!["UnitSpawnSlots"]![0]!["IsSelected"]=false,
                j=>j["Settlements"]![0]!["UnitSpawnSlots"]![0]!["BuildAvailabilityKnown"]=false,
                j=>j["Settlements"]![0]!["UnitSpawnSlots"]!.AsArray().Add(j["Settlements"]![0]!["UnitSpawnSlots"]![0]!.DeepClone()),
                j=>j["Settlements"]![0]!["AvailableSpawns"]![0]!["IsSelected"]=after,
                j=>j["Settlements"]![0]!["AvailableSpawns"]!.AsArray().RemoveAt(1),
                j=>j["Settlements"]![0]!["AvailableSpawns"]![1]!["Row"]=0,
                j=>j["Map"]!["ExploredTerritories"]![0]!["OwnerEmpireIndex"]=3,
                j=>j["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged",
                j=>j["Map"]!["ExploredHexTiles"]!.AsArray().Add(j["Map"]!["ExploredHexTiles"]![0]!.DeepClone())})
                Test(!Confirm(after?w with {After=change(w.After,alter)}:w with {Before=change(w.Before,alter)}));
        }
        string Body(string line,string? printed=null,string? delivery=null){
            var t=w with {Body="SUCCESS: "+(printed??line),Primary=change(w.Primary,j=>j["VerificationMessage"]=line),Delivery=delivery};
            var tool=Data(new{Delivery=new{Schema=1,BodyChars=t.Body.Length,BodySha256=Digest(t.Body)}});
            return SpawnFeedback(t,tool,d!);
        }
        const string lead="Spawn point for `Land` on City `37` moved to (2,3) (persistent for future units";
        const string build=" A unit of this spawn type is still buildable.";
        const string line=lead+"). Earlier (1,1) at F22. Confirmed tile #26 at F25."+build;
        Test(Body(line)=="Match");
        Test(Body(lead+"; the engine revalidated the construction queue)."+build)=="LocationOnly");
        Test(Body(line,delivery:"LastBatch")=="LastBatch");
        foreach(string label in new[]{"Land","37","(2,3)","(1,1)","F22","#26","F25","buildable"}){
            Test(Body(line.Replace(label,"x"))=="Mismatch");
            Test(Body(line,line.Replace(label,"x"))=="UnboundBody");
        }

        SimulationWitness Native(bool after){
            int f=after?25:22;
            var city=new{Id=37,Status="City",Column=1,Row=1,SpawnPoints=new{Rows=new[]{
                new{Kind="Land",Column=after?2:1,Row=after?3:1,Buildable=true}}}};
            var actual=Data(new{Seat=1,Frame=f+1,SpawnReadback=1,EconomicReadback=1,Settlements=new[]{city}});
            var mask=Convert.ToBase64String(Enumerable.Repeat((byte)255,6).ToArray());
            var source=Data(new{Turn=4,Frame=f,DetailSchema=3,SpawnReadback=1,CommandReadback=1,EconomicReadback=1,Revision=0,
                Game="city",Load="next",Tiles=48,One=1000,BeganUtc=start.AddSeconds(after?6:2),Utc=start.AddSeconds(after?7:3),
                Seats=new[]{new{Seat=1,Simulation=actual,VisibleMask=mask,ExploredMask=mask}}});
            return new(4,1,f,8,6,1000,actual,Digest(actual.GetRawText()),source);
        }
        var a=Native(false);var b=Native(true);
        SimulationWitness Edit(SimulationWitness s,Action<JsonNode> op){
            var z=change(s.Snapshot,op);
            var dir=z.List("Seats").First().P("Simulation");
            return s with {Actual=dir,NativeSha256=Digest(dir.GetRawText()),Snapshot=z};
        }
        Check[] facts=[new("GameEffect",4,1,7,25,"Spawn.PersistentSlotAndSelectedPin","Match","bound","bound")];
        string State(SimulationWitness first,SimulationWitness last)=>SpawnTarget(w,first,last,facts).State;
        Test(State(a,b)=="Match");
        Test(SpawnTarget(w,a,b,[]).State=="Unavailable");Test(SpawnTarget(w,a,b,[..facts,..facts]).State=="Unavailable");
        Test(State(a,b with {NativeSha256="x"})=="Unavailable");
        Test(SpawnSchema(Data(new{Seats=Array.Empty<int>()}))==0);
        Test(SpawnSchema(Edit(b,j=>j.AsObject().Remove("SpawnReadback")).Snapshot)==-1);
        Test(SpawnSchema(Edit(b,j=>j["Seats"]![0]!["Simulation"]!.AsObject().Remove("SpawnReadback")).Snapshot)==-1);
        Test(SpawnSchema(Edit(b,j=>j["Seats"]![0]!["Simulation"]!["Settlements"]![0]!["SpawnPoints"]=null).Snapshot)==1);
        static JsonNode Cell(JsonNode j)=>j["Seats"]![0]!["Simulation"]!["Settlements"]![0]!;
        static JsonNode Slot(JsonNode j)=>Cell(j)["SpawnPoints"]!["Rows"]![0]!;
        foreach(bool last in new[]{false,true}){
            string Vary(Action<JsonNode> op)=>last?State(a,Edit(b,op)):State(Edit(a,op),b);
            foreach(var alter in new Action<JsonNode>[]{
                j=>j["Seats"]![0]!["ExploredMask"]="AAAAAAAA",j=>j["Seats"]![0]!["VisibleMask"]="AAAAAAAA",
                j=>j["Seats"]![0]!["VisibleMask"]="aa",j=>j["Seats"]![0]!["Seat"]=2,
                j=>j["Seats"]![0]!["Simulation"]!["Frame"]=24,j=>j["Seats"]![0]!["Simulation"]!["SpawnReadback"]=2,
                j=>j["Revision"]=-1,j=>j["Load"]="other",j=>j["Game"]="other",j=>j["Turn"]=5,j=>j["Tiles"]=49,
                j=>j["Utc"]=start.AddSeconds(12),j=>j["BeganUtc"]=start.AddSeconds(12),
                j=>j["SpawnReadback"]=null,j=>Cell(j)["SpawnPoints"]=null,j=>Cell(j)["Id"]=36,j=>Cell(j)["Row"]=4,
                j=>Slot(j)["Column"]=8,j=>Slot(j)["Kind"]="Air",j=>Slot(j)["Kind"]="Unknown",
                j=>Slot(j).AsObject().Remove("Buildable"),j=>Slot(j)["Buildable"]="true",
                j=>Cell(j)["SpawnPoints"]!["Rows"]!.AsArray().Add(Slot(j).DeepClone())})
                Test(Vary(alter)=="Unavailable");
            Test(Vary(j=>Slot(j)["Buildable"]=false)=="Mismatch");
            Test(Vary(j=>Slot(j)["Row"]=2)=="Mismatch");
            Test(Vary(j=>Cell(j)["SpawnPoints"]!["Rows"]!.AsArray().Add(new JsonObject{
                ["Kind"]="Air",["Column"]=2,["Row"]=3,["Buildable"]=false}))=="Match");
        }
        Test(State(a,Edit(b,j=>j["BeganUtc"]=start.AddSeconds(4)))=="Unavailable");
    }
}
