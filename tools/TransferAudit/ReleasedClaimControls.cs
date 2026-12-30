using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ReleaseClaimChecks(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        int seq=0;
        void Test(bool value)=>check(value,"273.claim.release."+(++seq));
        const string name="Extension_ArtificialWonder_Test",part="Extension_ArtificialWonderParticipation_Test";
        J D(object o)=>JsonSerializer.SerializeToElement(o);
        J View(bool prior)
        {
            int? reader=prior?2:null;
            int price=prior?400:300;
            var card=new{DefinitionName=name,ParticipationDefinitionName=part,EraIndex=2,
                IsClaimedByViewer=prior,ClaimedByEmpireIndex=reader,ClaimerEmpireIndex=reader,CurrentEmpireIndex=reader,
                ClaimCheckKnown=true,CanClaimNow=false,UnclaimAvailabilityKnown=prior,CanUnclaimNow=prior,
                EraAtWhichItWasClaimed=prior?3:-1,Status=prior?"Claimed":"Unclaimed",IsInConstruction=false,IsBuilt=false,
                BuiltTileIndex=-1,Row=-1,Column=-1,PlacementSettlementGuid=0,WonderInfluenceThreshold=price,
                ClaimFailureFlags=(prior?"ArtificialWonderAlreadyClaimed|":"")+"NotEnoughWonderCulturalStock",
                UnclaimFailureFlags=prior?"None":""};
            var m=new{GameId="g",LoadId="l",BridgeVersion="0.6.20",Turn=7,EmpireIndex=2,EmpireGuid=83,IsAlive=true,
                NumberOfMajorEmpires=4,OwnFameExact=18.5m,WorldWidth=7,WorldHeight=9,SeatObservationSequence=prior?5:6,
                SandboxFrame=prior?30:33,CapturedAtUtc=prior?"2026-12-12T01:01:10Z":"2026-12-12T01:01:20Z"};
            var economy=new{FixedPointScale=1000,MoneyStockRaw=11050,MoneyStockExact=11.05m,InfluenceStockRaw=211250,
                InfluenceStockExact=211.25m};
            var panel=new{ArtificialWonders=new[]{card},EmpireWideConstructions=Array.Empty<object>(),
                ClaimInfluenceExact=price,WonderClaimInfluenceThreshold=price,ClaimableWondersTotalCount=0};
            return D(new{Meta=m,Economy=economy,WondersAndProjects=panel,UnavailableSections=Array.Empty<string>(),
                EraAndCulture=new{CurrentEraIndex=4}});
        }
        SimulationWitness Native(bool prior)
        {
            int f=prior?30:33;
            var row=new{Viewer=2,Owner=2,Definition=name,Status="Claimed",Era=3};
            var state=new{Seat=2,Frame=f+1,WonderReadback=1,ProjectReadback=1,EconomicReadback=1,Projects=Array.Empty<object>(),
                PendingWonders=new{Viewer=2,Claims=prior?new object[]{row}:Array.Empty<object>()},
                Balances=new{Influence=211250,Money=11050}};
            var raw=D(new{Game="g",Load="l",DetailSchema=3,Turn=7,Frame=f,One=1000,Tiles=63,
                BeganUtc=prior?"2026-12-12T01:01:07Z":"2026-12-12T01:01:15Z",Utc=prior?"2026-12-12T01:01:09Z":"2026-12-12T01:01:19Z",
                PopulationReadback=1,WonderReadback=1,Seats=new[]{new{Seat=2,Fame=18500,InfluenceStock=211250,Simulation=state}}});
            var sim=raw.P("Seats")[0].P("Simulation");
            return new(7,2,f,7,9,1000,sim,Digest(sim.GetRawText()),raw);
        }
        const string message="Released the claim on "+name+". The wonder is unclaimed. Net Influence change 0 (211.25 to 211.25).";
        const string note="\nObserved T7 E2 F30 -> F33 | Claim threshold 400 -> 300 Influence. Influence stock unchanged. ClaimableNow=0 at F33.";
        var ticket=D(new{ActionType=ReleaseWonder,OrderType=ReleaseOrder,ActionId="row",Succeeded=true,IsTimeout=false,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,EngineFailureFlags=Array.Empty<string>(),
            FailureCode="",OutcomeKind=1,VerificationMessage=message});
        var w=new ActionWitness(7,2,1,6,33,ReleaseWonder,ReleaseOrder,D(new{wonderName=name}),
            D(new{op=ReleaseWonder,item=name}),View(true),View(false),"SUCCESS: "+message,null){Primary=ticket,ExactReceiver=22};
        var c=ReadReleasedClaim(w);Test(c!=null);
        if(c==null)return;
        var a=Native(true);var b=Native(false);
        var proof=new Check("GameEffect",7,2,6,33,ReleaseObservation,"Match","bound","bound");
        bool ValidPair(SimulationWitness x,SimulationWitness y)=>ReleasedClaimTarget(w,x,y,[proof]).State=="Match";
        Test(ValidPair(a,b));Test(ReleasedClaimPacket(w,c));
        var fresh=w with{Body=w.Body+note,Primary=edit(ticket,x=>x["VerificationMessage"]=message+note)};
        Test(ReleasedClaimPacket(fresh,c));
        foreach(var d in new[]{w with{Body=""},w with{ExactReceiver=0},w with{Delivery="LastBatch"},w with{Body=w.Body+note},
            w with{Body=w.Body+"\nRefund complete"},w with{Body=w.Body+w.Body},fresh with{Body=w.Body},w with{Body=" "+w.Body}})
            Test(!ReleasedClaimPacket(d,c));
        foreach(string value in new[]{"F30","F33","E2","T7","400","300","unchanged","ClaimableNow=0","211.25",name,"SUCCESS"}){
            var wrong=fresh.Body.Replace(value,"wrong",StringComparison.Ordinal);
            Test(!ReleasedClaimPacket(fresh with {Body=wrong,Primary=edit(ticket,x=>x["VerificationMessage"]=wrong[9..])},c));
        }
        foreach(var d in new[]{w with{Seat=1},w with{Phase=2},w with{Round=0},w with{Kind="claim_wonder"},
            w with{Order="OrderClaimArtificialWonder"},w with{Args=D(new{op=ReleaseWonder,item=name,extra=1})},
            w with{Args=D(new{op="claim_wonder",item=name})},w with{Parameters=D(new{wonderName="Other"})},
            w with{Primary=edit(ticket,x=>x["IsTimeout"]=true)},w with{Primary=edit(ticket,x=>x["PostOrderResponseValue"]=0)},
            w with{Primary=edit(ticket,x=>x["FailureCode"]="rejected")},w with{Primary=default}})
            Test(ReadReleasedClaim(d)==null);
        ActionWitness EmpireCase(string left,string right)
        {
            J WithId(J v,string raw)=>edit(v,n=>n["Meta"]!["EmpireGuid"]=JsonNode.Parse(raw));
            return w with{Before=WithId(w.Before,left),After=WithId(w.After,right)};
        }
        Test(ReadReleasedClaim(EmpireCase("83","84"))==null);
        foreach(string raw in new[]{"null","0","-1","1.5","1e2","\"83\"","18446744073709551616"})
            Test(ReadReleasedClaim(EmpireCase(raw,raw))==null);
        Test(ReadReleasedClaim(EmpireCase("18446744073709551615","18446744073709551615"))!=null);
        JsonNode Panel(JsonNode n)=>n["WondersAndProjects"]!;
        JsonNode Card(JsonNode n)=>Panel(n)["ArtificialWonders"]![0]!;
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            n=>n["Meta"]!["GameId"]="other",n=>n["Meta"]!["LoadId"]="old",n=>n["Meta"]!["EmpireIndex"]=1,
            n=>n["Meta"]!["BridgeVersion"]="0.6.19",n=>n["Meta"]!["WorldSeed"]=1,n=>n["Meta"]!["IsAlive"]=false,
            n=>n["Meta"]!["EmpireGuid"]=0,n=>n["Meta"]!["OwnFameExact"]=100,n=>n["Meta"]!["Turn"]=8,
            n=>n["Meta"]!["CapturedAtUtc"]=null,n=>n["Meta"]!["SeatObservationSequence"]=0,
            n=>n["UnavailableSections"]=new JsonArray("WondersAndProjects"),n=>n["Economy"]!["FixedPointScale"]=1,
            n=>n["Economy"]!["MoneyStockRaw"]=11111,n=>n["Economy"]!["InfluenceStockExact"]=211.2m,
            n=>Panel(n)["ClaimInfluenceExact"]=0,n=>Panel(n)["ClaimableWondersTotalCount"]=1,
            n=>Panel(n)["EmpireWideConstructions"]=new JsonArray(new JsonObject{{"DefinitionName",name}}),
            n=>Panel(n)["ArtificialWonders"]!.AsArray().Add(Card(n).DeepClone()),n=>Card(n)["ClaimCheckKnown"]=false,
            n=>Card(n)["IsBuilt"]=true,n=>Card(n)["IsInConstruction"]=true,n=>Card(n)["BuiltTileIndex"]=0,
            n=>Card(n)["ClaimedByEmpireIndex"]=1,n=>Card(n)["CurrentEmpireIndex"]=1,n=>Card(n)["ClaimerEmpireIndex"]=1,
            n=>Card(n)["ParticipationDefinitionName"]="Changed",n=>Card(n)["PlacementSettlementGuid"]=33,
            n=>Card(n)["EraAtWhichItWasClaimed"]=5,n=>Card(n)["Status"]="Placed",
            n=>Card(n).AsObject().Remove("CanUnclaimNow"),n=>Card(n).AsObject().Remove("IsClaimedByViewer")
        }){
            Test(ReadReleasedClaim(w with{Before=edit(w.Before,change)})==null);
            Test(ReadReleasedClaim(w with{After=edit(w.After,change)})==null);
        }
        Test(ReleasedClaimTarget(w,a,b,[]).State!="Match");Test(ReleasedClaimTarget(w,a,b,[proof,proof]).State!="Match");
        Test(!ValidPair(b,a));Test(!ValidPair(a with{NativeSha256=""},b));Test(!ValidPair(a,b with{Viewer=3}));
        JsonNode Seat(JsonNode n)=>n["Seats"]![0]!;
        JsonNode Sim(JsonNode n)=>Seat(n)["Simulation"]!;
        JsonNode Claims(JsonNode n)=>Sim(n)["PendingWonders"]!["Claims"]!;
        SimulationWitness Edit(SimulationWitness x,Action<JsonNode> change){
            var v=edit(x.Snapshot,change);var sim=v.P("Seats")[0].P("Simulation");
            return x with{Snapshot=v,Actual=sim,NativeSha256=Digest(sim.GetRawText())};
        }
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            n=>n["Game"]="G",n=>n["Load"]="other",n=>n["Tiles"]=64,n=>n["Turn"]=8,n=>n["One"]=1,
            n=>n["Frame"]=29,n=>n["BeganUtc"]=null,n=>n["Utc"]="2026-12-12T01:01:22Z",
            n=>n["WonderReadback"]=0,n=>n["Seats"]!.AsArray().Add(Seat(n).DeepClone()),n=>Seat(n)["Fame"]=0,
            n=>Seat(n)["InfluenceStock"]=111,n=>Sim(n)["Balances"]!["Money"]=111,n=>Sim(n)["Balances"]!["Influence"]=111,
            n=>Sim(n)["ProjectReadback"]=0,n=>Sim(n)["EconomicReadback"]=0,n=>Sim(n)["Projects"]=null,
            n=>Sim(n)["PendingWonders"]=null,n=>Sim(n)["PendingWonders"]!["Viewer"]=3,
            n=>Sim(n)["Projects"]=new JsonArray(new JsonObject{{"Observed",new JsonObject{{"VerifiedSlot",true},{"Seat",2},{"Project",name},{"Participation",part},{"Tile",7}}}})
        }){
            Test(!ValidPair(Edit(a,change),b));Test(!ValidPair(a,Edit(b,change)));
        }
        Test(!ValidPair(a,Edit(b,n=>n["BeganUtc"]="2026-12-12T01:01:10Z")));
        Test(!ValidPair(Edit(a,n=>Claims(n).AsArray().Clear()),b));
        Test(!ValidPair(Edit(a,n=>Claims(n)[0]!["Era"]=1),b));
        Test(!ValidPair(Edit(a,n=>Claims(n)[0]!["Owner"]=1),b));
        Test(!ValidPair(Edit(a,n=>Claims(n).AsArray().Add(Claims(n)[0]!.DeepClone())),b));
        Test(!ValidPair(a,Edit(b,n=>Sim(n)["PendingWonders"]!["Claims"]=Claims(JsonNode.Parse(a.Snapshot.GetRawText())!).DeepClone())));
    }
}
