using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void SplitChecks(Action<bool,string> check){
        void Good(bool ok,string name)=>check(ok,"split-march."+name);
        static DateTimeOffset When(int f)=>DateTimeOffset.UnixEpoch.AddSeconds(f);
        const int t=12,seat=1,width=9,height=7,start=14,at=15,dest=16;
        static object Unit(int id,decimal mp)=>new{UnitGuid=id,DefinitionName="Test",MovementRatioExact=mp};
        static object Army(int id,int tile,object[] units,bool route=false)=>new{
            ArmyGuid=id,OwnerEmpireIndex=seat,Column=tile%width,Row=tile/width,TileIndex=tile,State="Idle",
            UnitsTotalCount=units.Length,Units=units,IsAutoExplore=false,IsLocked=false,IsRetreating=false,
            GoToDestinationTileIndex=route?(int?)dest:null,
            OwnCondition=new{OwnRosterVerified=true,HasGoToAction=route,CanFurtherGoToAction=false,IsLockedByBattle=false}};
        static J View(int f,bool hasFlag){
            var armies=new List<object>{Army(100,start,f==2?[Unit(71,1),Unit(72,1)]:[Unit(71,1)])};
            if(f>2)armies.Add(Army(200,f==3?at:dest,[Unit(72,f==3?0.6m:0.2m)],f==3));
            var cells=new[]{start,at,dest}.Select(tile=>new{
                TileIndex=tile,Column=tile%width,Row=tile/width,VisibilityState="LiveVisible",
                VisibleArmyGuid=tile==start?100:hasFlag && f>2 && tile==(f==3?at:dest)?200:0}).ToArray();
            return PJ(new{Meta=new{IsAlive=true,Turn=t,EmpireIndex=seat,EmpireGuid=42,WorldSeed=(int?)null,GameId="session",
                LoadId="load",BridgeVersion="0.6.20",WorldWidth=width,WorldHeight=height,WorldWrap=false,
                SandboxFrame=f,SeatObservationSequence=f*10,CapturedAtUtc=When(f)},UnavailableSections=Array.Empty<string>(),
                Map=new{HexTilesIncluded=true,ExploredHexTiles=cells},Military=new{OwnArmies=armies,
                  OwnSquadrons=Array.Empty<object>(),VisibleForeignArmies=Array.Empty<object>()}});
        }
        static SimulationWitness Wrap(J sim,int f){
            string mask=Convert.ToBase64String(Enumerable.Repeat((byte)255,8).ToArray());
            J snap=PJ(new{Frame=f,Revision=0,Turn=t,DetailSchema=3,One=1000,Game="session",Load="load",Tiles=width*height,
                TravelReadback=1,BeganUtc=When(f).AddMilliseconds(-50),Utc=When(f).AddMilliseconds(-30),
                Seats=new[]{new{Seat=seat,VisibleMask=mask,ExploredMask=mask,Simulation=sim}}});
            return new(t,seat,f,width,height,1000,sim,Digest(sim.GetRawText()),snap);
        }
        static SimulationWitness Sim(int f){
            var src=View(f,true).P("Military").List("OwnArmies").ToArray();
            return Wrap(PJ(new{Seat=seat,Frame=f+1,TravelReadback=1,
                Armies=src.Select(a=>new{Id=a.I("ArmyGuid"),Column=a.I("Column"),Row=a.I("Row"),State="Idle",
                    Units=a.List("Units").Select(u=>u.I("UnitGuid")).ToArray()}).ToArray(),
                Travel=src.Select(a=>new{Id=a.I("ArmyGuid"),Viewer=seat,Column=a.I("Column"),Row=a.I("Row"),
                    Active=a.At("OwnCondition.HasGoToAction").ValueKind==JsonValueKind.True,Destination=a.P("GoToDestinationTileIndex"),
                    Units=a.List("Units").Select(u=>new{Id=u.I("UnitGuid"),Movement=(int)(u.P("MovementRatioExact").D()!.Value*1000)}).ToArray()}).ToArray()}),f);
        }
        const string text="OrderSplitAndGoTo confirmed. New army 200 is moving to tile 16.";
        J p=PJ(new{armyGuid="100",unitGuids="72",fromFrame="2",expectedOrigin="14",observedRoster="71,72",cursor="Move",tileIndex="16",acceptConditions="None"});
        J q=PJ(new{armyId="100",units="72",x=7,y=1,cursor="Move",acceptConditions="None"});
        J ticket=PJ(new{ActionType="army_cursor_order",OrderType="OrderSplitAndGoTo",Succeeded=true,ActionId="cursor",
            IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode="",
            EngineFailureFlags=Array.Empty<string>(),PathResultStatus="Success",VerificationMessage=text});
        static J Token(string body)=>PJ(new{Delivery=new{Schema=1,BodySha256=Digest(body),BodyChars=body.Length}});
        var w=new ActionWitness(t,seat,1,1,3,"army_cursor_order","OrderSplitAndGoTo",p,q,View(2,false),View(3,true),
            "SUCCESS: "+text,null){Primary=ticket};
        Check[] facts=[new("GameEffect",t,seat,1,3,"SplitAndMarch","InTransit","bound","bound")];
        var pre=Sim(2);var post=Sim(3);
        var leg=ReadSplitLeg(w);
        Good(leg==new SplitLeg("100","200","72",start,at,dest,true),"selected-unit");
        Good(SplitSimulation(pre,w.Before,dest,start)==true && SplitSimulation(post,w.After,dest,at)==true,"native-reads");
        Good(SplitTarget(w,pre,post,facts) is {State:"InTransit",Evidence:"ConfirmedSplitAndMarch"},"route-not-arrival");
        Good(SplitTarget(w,pre,post,[]) is {State:"Unavailable"},"execution-required");
        Good(SplitTarget(w,pre,post,[facts[0],facts[0]]) is {State:"Unavailable"},"one-proof");
        var delayed=w with{After=View(3,false)};
        Good(SplitTarget(delayed,pre,post,facts) is {State:"InTransit",Evidence:"ConfirmedSplitAndMarchWithoutMapFlag"},"roster-without-pin");
        Good(SplitBody(w,Token(w.Body),leg!)=="RouteOnly","old-body");
        foreach(bool has in new[]{true,false}){
            var x=has?w:delayed;
            var split=ReadSplitLeg(x)!;
            string detail=has?"Army 200 in transit at tile 15. It cannot use continue_routes now. Check military next turn.":
                "Roster shows army 200 in transit at tile 15. No map marker. Recheck military next turn.";
            string msg=text+"\nF3 unit 72 left 100. "+detail;
            var changed=x with{Body="SUCCESS: "+msg,Primary=PE(ticket,n=>n["VerificationMessage"]=msg)};
            Good(SplitBody(changed,Token(changed.Body),split)!=null,"new-feedback-"+has);
            Good(SplitBody(changed,Token(w.Body),split)==null,"wrong-summary-"+has);
            Good(SplitBody(changed with{Delivery="Pending"},Token(changed.Body),split)==null,"no-successor-"+has);
            Good(SplitBody(changed,Token(changed.Body),split with{Marker=!has})==null,"marker-conflict-"+has);
            Good(SplitBody(changed with{Primary=ticket},Token(changed.Body),split)==null,"receipt-conflict-"+has);
        }
        void Block(string label,Action<JsonNode> change,bool before=false){
            var y=before?w with{Before=PE(w.Before,change)}:w with{After=PE(w.After,change)};
            Good(ReadSplitLeg(y)==null && SplitTarget(y,pre,post,facts).State!="InTransit","reject-"+label);
        }
        Block("wrong-seat",n=>n["Meta"]!["EmpireIndex"]=0);
        Block("loaded",n=>n["Meta"]!["LoadId"]="another");
        Block("reused-observation",n=>n["Meta"]!["SeatObservationSequence"]=20);
        Block("time-back",n=>n["Meta"]!["CapturedAtUtc"]=When(1));
        Block("wrong-frame",n=>n["Meta"]!["SandboxFrame"]=4);
        Block("seed",n=>n["Meta"]!["WorldSeed"]=1);
        Block("fog",n=>n["Map"]!["ExploredHexTiles"]![2]!["VisibilityState"]="ExploredFogged");
        Block("source-fog",n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="Unknown",true);
        Block("other-flag",n=>n["Map"]!["ExploredHexTiles"]![1]!["VisibleArmyGuid"]=101);
        Block("same-marker-twice",n=>n["Map"]!["ExploredHexTiles"]![2]!["VisibleArmyGuid"]=200);
        Block("duplicate-cell",n=>{var z=n["Map"]!["ExploredHexTiles"]!.AsArray();z.Add(z[1]!.DeepClone());});
        Block("squadron",n=>n["Military"]!["OwnSquadrons"]!.AsArray().Add(new JsonObject()));
        Block("not-selected",n=>n["Military"]!["OwnArmies"]![1]!["Units"]![0]!["UnitGuid"]=73);
        Block("wrong-type",n=>n["Military"]!["OwnArmies"]![1]!["Units"]![0]!["DefinitionName"]="Other");
        Block("no-progress",n=>n["Military"]!["OwnArmies"]![1]!["Units"]![0]!["MovementRatioExact"]=1);
        Block("changed-parent",n=>n["Military"]!["OwnArmies"]![0]!["ArmyGuid"]=301);
        Block("two-memberships",n=>n["Military"]!["OwnArmies"]![0]!["Units"]![0]!["UnitGuid"]=72);
        Block("not-verified",n=>n["Military"]!["OwnArmies"]![1]!["OwnCondition"]!["OwnRosterVerified"]=false);
        Block("battle",n=>n["Military"]!["OwnArmies"]![0]!["OwnCondition"]!["IsLockedByBattle"]=true,true);
        Block("auto",n=>n["Military"]!["OwnArmies"]![1]!["IsAutoExplore"]=true);
        Block("cannot-relate",n=>n["Military"]!["OwnArmies"]![1]!["GoToDestinationTileIndex"]=14);
        Block("inactive",n=>n["Military"]!["OwnArmies"]![1]!["OwnCondition"]!["HasGoToAction"]=false);
        Block("resume-available",n=>n["Military"]!["OwnArmies"]![1]!["OwnCondition"]!["CanFurtherGoToAction"]=true);
        Block("hidden-collision",n=>n["Military"]!["VisibleForeignArmies"]!.AsArray().Add(new JsonObject{["TileIndex"]=15}));
        Good(ReadSplitLeg(w with{Args=PE(q,n=>n["units"]="72,71")})==null,"no-group");
        Good(ReadSplitLeg(w with{Args=PE(q,n=>n["x"]=8)})==null,"wrong-input");
        Good(ReadSplitLeg(w with{Args=PE(q,n=>n["units"]=72)})==null,"canonical-unit");
        Good(ReadSplitLeg(w with{Parameters=PE(p,n=>n["observedRoster"]="71,72,73")})==null,"roster-stale");
        Good(ReadSplitLeg(w with{Parameters=PE(p,n=>n["expectedOrigin"]="15")})==null,"stale-origin");
        Good(ReadSplitLeg(w with{Primary=PE(ticket,n=>n["PathResultStatus"]="Unknown")})==null,"no-path");
        Good(ReadSplitLeg(w with{Primary=PE(ticket,n=>n["Succeeded"]=false)})==null,"no-order");
        void Conflict(string why,Action<JsonNode> mutate){
            var s=Wrap(PE(post.Actual,mutate),3);
            Good(SplitTarget(w,pre,s,facts) is {State:"Mismatch"},"sim-conflict-"+why);
        }
        Conflict("destination",n=>n["Travel"]![1]!["Destination"]=14);
        Conflict("movement",n=>n["Travel"]![1]!["Units"]![0]!["Movement"]=1000);
        Conflict("position",n=>n["Armies"]![1]!["Column"]=0);
        Conflict("origin",n=>n["Armies"]![0]!["Column"]=1);
        Conflict("member",n=>n["Armies"]![1]!["Units"]![0]=83);
        Conflict("active",n=>n["Travel"]![1]!["Active"]=false);
        foreach(string key in new[]{"VisibleMask","ExploredMask"}){
            var bad=post with{Snapshot=PE(post.Snapshot,n=>n["Seats"]![0]![key]=Convert.ToBase64String(new byte[8]))};
            Good(SplitTarget(w,pre,bad,facts).State=="Unavailable","visibility-"+key);
        }
        var late=post with{Snapshot=PE(post.Snapshot,n=>n["Utc"]=When(3).AddMilliseconds(1))};
        Good(SplitTarget(w,pre,late,facts).State=="Unavailable","no-late-substitution");
        Good(SplitTarget(w,pre,post with{NativeSha256=pre.NativeSha256},facts).State=="Unavailable","digest");
        Good(AtSplitGoal(w.After,leg!,t,seat,3,"none",post)==null,"still-en-route");
        Good(AtSplitGoal(View(4,true),leg!,t,seat,4,"later",Sim(4)) is
            {Marker:"Matched",NativeStatus:"SameSimulationRosterAndPosition",Frame:4},"later-confirmed");
        Good(AtSplitGoal(View(4,false),leg!,t,seat,4,"later",Sim(4)) is
            {Marker:"ExplicitZero",NativeStatus:"SameSimulationRosterAndPosition"},"later-no-flag");
        Good(AtSplitGoal(View(4,true),leg!,t,seat,4,"later",null) is {NativeStatus:"NotAvailable"},"no-native");
        Good(AtSplitGoal(View(4,true),leg! with{Unit="71"},t,seat,4,"later",Sim(4))==null,"later-other-unit");

        // The source decision and its full result can be disposed before the
        // later, independently checked player pages and simulation are available.
        const string receipt="synthetic-receipt";
        var source=PJ(new{Turn=t,EmpireIndex=seat,ReceiptId=receipt,ActionId="cursor"});
        var unrelated=PJ(new{Turn=t,EmpireIndex=seat,ActionId="other",ActionType="city_queue",Parameters=new{city="99"}});
        var issued=PE(Token(w.Body),n=>{n["ReceiptId"]=receipt;n["ProviderCallSequence"]=7;});
        var origin=PJ(new{Seq=2,Stage="post_settle",Sha256=Digest(w.After.GetRawText())});
        var result=SplitTarget(w,pre,post,facts) with{Post=origin.S("Sha256")};
        J Later(int seq,int f)=>PJ(new{Turn=t,Seat=seat,ActionId="other",Seq=seq,SandboxFrame=f,Stage="pre_action",
            Sha256=Digest(View(f,true).GetRawText()),RelativePath="synthetic"});
        Trial Archive(params J[] entries)=>new(new TransitControl([source,unrelated],[issued]),[],entries,PJ(new{}));
        var snapshot=Archive();
        using(var oldPage=JsonDocument.Parse(w.Before.GetRawText()))
        using(var newPage=JsonDocument.Parse(w.After.GetRawText())){
            snapshot.QueueSplitObservations(w with{Before=oldPage.RootElement,After=newPage.RootElement},source,issued,origin,result);
        }
        var retained=snapshot.splitFollowups.Single();
        var expectedArmy=w.After.P("Military").List("OwnArmies").Single(x=>ArmyNumber(x)=="200");
        Good(retained.Meta.GetRawText()==w.After.P("Meta").GetRawText() &&
            retained.Army.GetRawText()==expectedArmy.GetRawText() && retained.Receipt=="RouteOnly" && retained.Leg==leg &&
            snapshot.checks.Count==0 && snapshot.splitReports.Count==0,"retained-subtrees");
        var detached=Archive();
        detached.QueueSplitObservations(w,source,issued,origin,result);
        var independent=detached.splitFollowups.Single();
        Good(!independent.Meta.Equals(w.After.P("Meta")) && !independent.Army.Equals(expectedArmy) &&
            SameData(independent.Meta,retained.Meta) && SameData(independent.Army,retained.Army),"no-owner-alias");
        var noPages=PJ(snapshot.SplitReport());
        var stop=noPages.List("Rows").Single();
        Good(stop.S("Stop")=="NoLaterGoalInWindow" && stop.S("Feedback")=="RouteOnly" &&
            stop.S("ActionSha")==Digest("cursor") && stop.S("State")=="InTransit" && stop.I("Sequence")==7 &&
            !stop.B("ArrivalCreditedAtReceipt") && !stop.P("GoalRead").Known() &&
            snapshot.splitFollowups.Count==0 && PJ(snapshot.SplitReport()).I("Count")==1,"one-empty-window");
        var rejected=Archive();
        rejected.QueueSplitObservations(w,source,issued,origin,result with{Post=Digest("different")});
        rejected.QueueSplitObservations(w,source,issued,origin,result with{State="Mismatch"});
        rejected.QueueSplitObservations(w with{Parameters=PE(p,n=>n["tileIndex"]="17")},source,issued,origin,result);
        Good(rejected.splitFollowups.Count==0,"no-unverified-origin");
        J Inspect(J repeated,J next,bool paired){
            var trial=Archive(Later(3,3),Later(4,4));
            if(paired)trial.directByView[Digest(View(4,true).GetRawText())]=Sim(4);
            trial.RecordSplitObservations(retained,(_,_,_,frame,_,_)=>frame==3?repeated:next);
            return PJ(trial.splitReports.Single());
        }
        var observed=Inspect(w.After,View(4,true),true);
        Good(observed.S("Stop")=="LaterMarkerAtGoal" && observed.I("Examined")==1 &&
            observed.At("GoalRead.NativeStatus").Value()=="SameSimulationRosterAndPosition" &&
            observed.At("FlagRead.Frame").D()==4 && !observed.B("ArrivalCreditedAtReceipt"),"later-proof-only");
        Good(Inspect(w.After,View(4,true),false).At("GoalRead.NativeStatus").Value()=="NotAvailable","no-inferred-native");
        var changedArmy=PE(w.After,n=>n["Military"]!["OwnArmies"]![1]!["ExtraField"]=true);
        Good(Inspect(changedArmy,View(4,true),false).S("Stop")=="OtherViewAtFrame","full-repeated-army");
        var wrongLoad=PE(View(4,true),n=>n["Meta"]!["LoadId"]="other");
        Good(Inspect(w.After,wrongLoad,false).S("Stop")=="ClockOrScopeChanged","later-other-load");
    }
}
