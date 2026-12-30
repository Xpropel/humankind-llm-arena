using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ArmyHealControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        void Test(bool ok,string tag)=>check(ok,"heal."+tag);
        J Data(object value)=>JsonSerializer.SerializeToElement(value);
        const string kind="heal_units",order="OrderHealUnits";
        J View(bool before){
            int frame=before?21:24;
            object Unit(int id,decimal hp,int cost)=>new{UnitGuid=id,DefinitionName="Type_"+id,
                HealthRatio=before?hp:1,HealCostExact=before?cost:0,HealCostKnown=true,
                HealResourcesMet=true,CanHealNow=before && cost>0};
            var meta=new{WorldWidth=4,WorldHeight=3,GameId="g",LoadId="s",BridgeVersion="x",Turn=8,EmpireIndex=2,
                SandboxFrame=frame,SeatObservationSequence=frame+5,IsAlive=true,
                CapturedAtUtc=before?"2026-12-01T12:00:02Z":"2026-12-01T12:00:05Z"};
            var army=new{ArmyGuid=90,OwnerEmpireIndex=2,TileIndex=6,Column=2,Row=1,UnitsTotalCount=3,
                OwnCondition=new{OwnRosterVerified=true,HasGoToAction=false,IsLockedByBattle=false,
                    HealQuote=new{MoneyExact=10,EnoughStrategicForOne=true,EnoughMoney=true,ResourceEligibleUnitIds=new[]{42,41}}},
                GoToDestinationTileIndex=(int?)null,
                Units=new[]{Unit(41,.5m,7),Unit(42,.75m,3),Unit(43,1,0)}};
            return Data(new{Meta=meta,Economy=new{FixedPointScale=1000,MoneyStockRaw=before?18000:8000,
                MoneyStockExact=before?18:8},Military=new{OwnArmies=new[]{army}},UnavailableSections=Array.Empty<string>()});
        }
        var ticket=Data(new{ActionType=kind,OrderType=order,OutcomeKind=1,Succeeded=true,IsTimeout=false,OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode="",EngineFailureFlags=Array.Empty<string>()});
        string text="SUCCESS: Army 90. Verified 41 HP 50% → 100%, 42 HP 75% → 100%. Treasury 18 -> 8.\n"+
            "- **Updated this turn** Money=8";
        var w=new ActionWitness(8,2,1,7,24,kind,order,Data(new{entityGuid="90",unitGuids="41,42"}),
            Data(new{op="heal",armyId="90",units="41,42"}),View(true),View(false),text,null){Primary=ticket};
        var own=ReadArmyHeal(w);
        Test(own!=null && own.Quote==10 && own.Units.Length==2 && HealFeedback(w,own),"twoUnits");
        void Bad(ActionWitness v,string tag)=>Test(ReadArmyHeal(v)==null,tag);
        void Left(Action<JsonNode> f,string tag)=>Bad(w with{Before=edit(w.Before,f)},tag);
        void Right(Action<JsonNode> f,string tag)=>Bad(w with{After=edit(w.After,f)},tag);
        JsonNode Army(JsonNode v)=>v["Military"]!["OwnArmies"]![0]!;
        JsonNode Member(JsonNode v,int i)=>Army(v)["Units"]![i]!;
        Bad(w with{Order="OrderUpgradeUnits"},"order");
        Bad(w with{Seat=3},"seat");
        Bad(w with{Parameters=Data(new{entityGuid="90",unitGuids="41,41"})},"duplicateSelection");
        Bad(w with{Args=Data(new{op="heal",armyId="90",units="42,41"})},"argumentOrder");
        Bad(w with{Args=Data(new{op="heal",armyId="90",squadronId="90",units="41,42"})},"unitScope");
        Bad(w with{Primary=edit(ticket,n=>n["IsTimeout"]=true)},"timeout");
        Bad(w with{Primary=edit(ticket,n=>n["OutcomeKind"]=2)},"pending");
        Bad(w with{Primary=edit(ticket,n=>n["PostOrderResponseValue"]=0)},"receipt");
        Left(n=>n["Meta"]!["GameId"]="x","game");
        Right(n=>n["Meta"]!["LoadId"]="x","load");
        Right(n=>n["Meta"]!["SandboxFrame"]=21,"frame");
        Right(n=>n["Meta"]!["SeatObservationSequence"]=1,"observation");
        Right(n=>n["UnavailableSections"]!.AsArray().Add("Military"),"missingSection");
        Left(n=>Member(n,0)["HealthRatio"]=1,"notDamaged");
        Right(n=>Member(n,1)["HealthRatio"]=.75m,"skippedSecond");
        Right(n=>Member(n,2)["HealthRatio"]=.4m,"collateral");
        Right(n=>Member(n,1)["UnitGuid"]=41,"duplicateRoster");
        Right(n=>Member(n,0)["DefinitionName"]="Changed","definition");
        Left(n=>Member(n,0)["CanHealNow"]=false,"preflight");
        Left(n=>Member(n,0)["HealResourcesMet"]=false,"resources");
        Left(n=>Member(n,0)["HealCostKnown"]=false,"unknownQuote");
        Left(n=>Member(n,0)["HealCostExact"]=6,"wrongQuote");
        Left(n=>Army(n)["OwnCondition"]!["HealQuote"]!["MoneyExact"]=9,"groupPrice");
        Right(n=>Army(n)["TileIndex"]=5,"moved");
        Right(n=>Army(n)["OwnerEmpireIndex"]=0,"wrongArmyOwner");
        Right(n=>n["Economy"]!["MoneyStockRaw"]=7900,"cashPrecision");
        Right(n=>{n["Economy"]!["MoneyStockRaw"]=7000;n["Economy"]!["MoneyStockExact"]=7;},"netMismatch");
        void RejectText(string body,string tag)=>Test(!HealFeedback(w with{Body=body},own!),tag);
        RejectText(text.Replace("Army 90","Army 91"),"feedbackArmy");
        RejectText(text.Replace("42 HP","43 HP"),"feedbackUnit");
        RejectText(text.Replace(", 42 HP 75% → 100%",""),"feedbackPartial");
        RejectText(text.Replace("50%","55%"),"feedbackHP");
        RejectText(text.Replace("18 -> 8","18 -> 9"),"feedbackCash");
        RejectText(text.Replace("Money=8","Money=9"),"feedbackCounter");
        RejectText(text+"\n"+text,"duplicateMessage");
        RejectText(text+"\n- Buyout estimates F24, each from 8 Money | SUCCESS: Army 91","injectedMessage");
        Test(!HealFeedback(w with{Delivery="NoFollowingRequest"},own!),"missingRecipient");
        SimulationWitness Native(bool before){
            int frame=before?21:24;
            int cash=before?18000:8000;
            object Unit(int id,int hp)=>new{Id=id,Health=before?hp:1000};
            object Mirror(int id,int hp)=>new{Id=id,HealthRaw=before?hp:1000,Name="Type_"+id};
            var sim=new{Seat=2,Frame=frame+1,TravelReadback=1,EconomicReadback=1,Balances=new{Money=cash},
                Armies=new[]{new{Id=90,Row=1,Column=2,Units=new[]{41,42,43}}},
                Travel=new[]{new{Id=90,Viewer=2,Row=1,Column=2,Active=false,Destination=(int?)null,
                    Units=new[]{Unit(41,500),Unit(42,750),Unit(43,1000)}}}};
            var snap=Data(new{Game="g",Load="s",Turn=8,Frame=frame,One=1000,Tiles=12,DetailSchema=3,
                BeganUtc="2026-12-01T12:00:00Z",Utc="2026-12-01T12:00:01Z",
                Seats=new[]{new{Seat=2,MoneyStock=cash,Simulation=sim,
                    OwnArmies=new[]{new{Id=90,TileIndex=6,Members=new[]{Mirror(41,500),Mirror(42,750),Mirror(43,1000)}}}}}});
            return new(8,2,frame,4,3,1000,Data(sim),Digest(Data(sim).GetRawText()),snap);
        }
        var a=Native(true);var b=Native(false);
        Check[] rows=[new("GameEffect",8,2,7,24,"heal_units.SelectionHPAndNet","Match","verified","verified")];
        TargetAssessment Verdict(SimulationWitness post)=>HealTarget(w,a,post,rows);
        Test(Verdict(b).State=="Match","native");
        Test(HealTarget(w,a,b,[]).State=="Unavailable","noPlayerBinding");
        Test(Verdict(b with{Snapshot=default}).State=="Unavailable","noNativeSnapshot");
        Test(Verdict(b with{Frame=25}).State=="Unavailable","wrongNativeClock");
        Test(Verdict(b with{NativeSha256=Digest("wrong")}).State=="Unavailable","staleNativeDigest");
        SimulationWitness Change(Action<JsonNode> f){
            J h=edit(b.Snapshot,f);
            J sim=h.List("Seats").Single().P("Simulation");
            return b with{Actual=sim,Snapshot=h,NativeSha256=Digest(sim.GetRawText())};
        }
        JsonNode Seat(JsonNode h)=>h["Seats"]![0]!;
        JsonNode Sim(JsonNode h)=>Seat(h)["Simulation"]!;
        Test(Verdict(Change(h=>h["Load"]="next")).State=="Unavailable","nativeLoad");
        Test(Verdict(Change(h=>h["Utc"]="2026-12-01T12:00:06Z")).State=="Unavailable","late");
        Test(Verdict(Change(h=>Sim(h)["TravelReadback"]=0)).State=="Unavailable","noTravel");
        Test(Verdict(Change(h=>Sim(h)["Balances"]!["Money"]=null)).State=="Unavailable","noNativeMoney");
        Test(Verdict(Change(h=>Sim(h)["Balances"]!["Money"]=7999)).State=="Mismatch","nativeMoney");
        Test(Verdict(Change(h=>Sim(h)["Travel"]![0]!["Units"]![0]!["Health"]=900)).State=="Mismatch","nativeHP");
        Test(Verdict(Change(h=>Sim(h)["Travel"]![0]!["Units"]![0]!["Health"]=null)).State=="Unavailable","missingNativeHP");
        Test(Verdict(Change(h=>Seat(h)["OwnArmies"]![0]!["Members"]![1]!["HealthRaw"]=900)).State=="Mismatch","memberHP");
    }
}
