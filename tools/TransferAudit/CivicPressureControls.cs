using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;

internal sealed partial class Trial
{
    static void PressureControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Row(object o)=>JsonSerializer.SerializeToElement(o);
        string id="osmosis:"+new string('f',32);
        const string kind="resolve_osmosis_event",order="OrderDiscardCulturalOsmosisEvent",law="Civics_Justice01";
        const string keep=law+"_Choice01",other=law+"_Choice02";
        var sale=new{IsChoice=true,PlayerEventId=id,Receiver=3,SettlementGuid=757,TerritoryIndex=44,OsmosisType="CivicsShakedown",
            ItemName=law,CivicChoiceName=other,DiscardOrderValid=true,DiscardFailureFlags="None",EffectsDefinition="OsmosisEffectsCivicsShakedown",
            DiscardScienceBoost=0,DiscardScienceBoostExact=0,DiscardInfluenceCostExact=0,DiscardInfluenceCost=0,
            CivicsPublicOrderPenalty=-50,CivicsPublicOrderPenaltyExact=-50};
        var prior=new{DescriptorName="Effect_District",Gain=-50,GainExact=-50,GainRaw=-50000,SourceType="Settlement",Operation="Sub"};
        var added=new{DescriptorName="Effect_Status_City_Defiant",Gain=-50,GainExact=-50,GainRaw=-50000,SourceType="Settlement",Operation="Sub"};
        J View(bool post){
            int f=post?402:399;int target=post?0:49;
            return Row(new{Meta=new{EmpireIndex=3,Turn=14,GameId="g",LoadId="l",BridgeVersion="0.6.20",IsAlive=true,
                SeatObservationSequence=post?93:92,CapturedAtUtc=post?"2026-12-27T02:00:02+00:00":"2026-12-27T02:00:01+00:00",
                SandboxFrame=f,WorldWidth=76,WorldHeight=43},UnavailableSections=Array.Empty<string>(),
                Settlements=new[]{new{SettlementGuid=757,Status="City",MainTerritoryIndex=44,TileIndex=1193,Column=53,Row=15,
                    StabilityCurrent=51.5M,StabilityTarget=target,LiveMeasures=new{ExactYields=new{StabilityCurrent=51.5M,StabilityTarget=target}},
                    StabilityBreakdown=post?new[]{prior,added}:new[]{prior}}},
                Economy=new{FixedPointScale=1000,MoneyStock=72,MoneyStockExact=72,MoneyStockRaw=72000,
                    InfluenceStock=98.2M,InfluenceStockExact=98.2M,InfluenceStockRaw=98200},
                Technology=new{CompletedCount=1,AllTechnologies=new[]{new{DefinitionName="Tech_A",State="Completed"}}},
                CultureAndCivics=new{OsmosisListComplete=true,ActiveOsmosisEvents=post?Array.Empty<object>():new object[]{sale},
                    Civics=new[]{new{Status="Enacted",ActiveChoiceName=keep,DefinitionName=law,
                        Choices=new[]{new{ChoiceIndex=0,Name=keep},new{ChoiceIndex=1,Name=other}}}}}});
        }
        var ticket=Row(new{OrderType=order,ActionType=kind,Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",
            PostOrderResponseValue=1,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
        var w=new ActionWitness(14,3,1,2,402,kind,order,Row(new{playerEventId=id,decision="discard"}),
            Row(new{eventId=id,choice="discard"}),View(false),View(true),"",null){Primary=ticket};
        var data=ReadPressure(w);
        check(data is {Modifier:-50,From.Target:49,To.Target:0,To.Current:51.5M,To.Retained:keep} && CivicOffer(w) && GrantReading(w)==null,"95.effect");
        if(data==null)return;
        string main=PressureMessage(data,true);string old=PressureMessage(data,false);
        check(PressureReport(data,main)=="Match" && PressureReport(data,old)=="NoCivicDetail" &&
            main.EndsWith("New Defiant stability modifier -50 | Current 51.5 -> 51.5 | Target 49 -> 0."),"95.current-and-target");
        foreach(string t in new[]{main+"\nNew Defiant stability modifier -50",main.Replace(" -> 0."," -> -1."),
            main.Replace("51.5 -> 51.5","51.5 -> 1.5"),main.Replace(keep,other),main.Replace("City 757","City 758"),
            main.Replace(" -50 "," -51 "),main.Replace("98.2","0"),main.Replace("F402","F403"),main.Replace("Choice02","Choice01")})
            check(PressureReport(data,t)=="Mismatch","95.bad-receipt-"+Digest(t)[..8]);
        check(ReadPressure(w with{Primary=edit(ticket,n=>n["Succeeded"]=false)})==null &&
            ReadPressure(w with{Args=edit(w.Args,n=>n["eventId"]="other")})==null &&
            ReadPressure(w with{Parameters=edit(w.Parameters,n=>n["decision"]="purchase")})==null,"95.ticket");
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("actor",n=>n["Receiver"]=2),("private",n=>n["PoolAllocationIndex"]=1),("price",n=>n["CivicsPublicOrderPenaltyExact"]=-49),
            ("decision",n=>n["DiscardOrderValid"]=false),("stale",n=>n["DiscardFailureFlags"]="Expired"),("target",n=>n["SettlementGuid"]=736),
            ("area",n=>n["TerritoryIndex"]=45),("repeat",n=>n["CivicChoiceName"]=keep),("other",n=>n["CivicChoiceName"]="Unknown"),
            ("type",n=>n["OsmosisType"]="TechnologyForSale"),("charge",n=>{n["DiscardInfluenceCost"]=1;n["DiscardInfluenceCostExact"]=1;}),
            ("boost",n=>{n["DiscardScienceBoost"]=1;n["DiscardScienceBoostExact"]=1;})})
            check(ReadPressure(w with{Before=edit(w.Before,n=>change(n["CultureAndCivics"]!["ActiveOsmosisEvents"]![0]!))})==null,"95.offer-"+key);
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("load",n=>n["Meta"]!["LoadId"]="a"),("clock",n=>n["Meta"]!["SandboxFrame"]=399),("seed",n=>n["Meta"]!["WorldSeed"]=0),
            ("stamp",n=>n["Meta"]!["CapturedAtUtc"]="2026-12-27T02:00:01+00:00"),("obs",n=>n["Meta"]!["SeatObservationSequence"]=92),
            ("series",n=>n["CultureAndCivics"]!["OsmosisListComplete"]=false),
            ("still",n=>n["CultureAndCivics"]!["ActiveOsmosisEvents"]!.AsArray().Add(JsonSerializer.SerializeToNode(sale))),
            ("law",n=>n["CultureAndCivics"]!["Civics"]![0]!["ActiveChoiceName"]=other),
            ("choice",n=>n["CultureAndCivics"]!["Civics"]![0]!["Choices"]![0]!["ChoiceIndex"]=1),
            ("gain",n=>n["Settlements"]![0]!["StabilityBreakdown"]![1]!["GainRaw"]=-49999),
            ("site",n=>n["Settlements"]![0]!["Status"]="Camp"),("tile",n=>n["Settlements"]![0]!["Row"]=1),
            ("amount",n=>n["Settlements"]![0]!["StabilityCurrent"]=0),("target",n=>n["Settlements"]![0]!["StabilityTarget"]=1),
            ("cash",n=>n["Economy"]!["MoneyStockRaw"]=0),("done",n=>n["Technology"]!["CompletedCount"]=0),
            ("absent",n=>n["Settlements"]![0]!["StabilityBreakdown"]!.AsArray().RemoveAt(1)),
            ("repeated",n=>n["Settlements"]![0]!["StabilityBreakdown"]!.AsArray().Add(JsonSerializer.SerializeToNode(added)))})
            check(ReadPressure(w with{After=edit(w.After,change)})==null,"95.after-"+key);
        check(ReadPressure(w with{Before=edit(w.Before,n=>n["Settlements"]![0]!["StabilityBreakdown"]!.AsArray()
            .Add(JsonSerializer.SerializeToNode(added)))})==null,"95.preexisting");
        SimulationWitness Sim(bool post){
            int f=post?402:399;
            var card=new{Viewer=3,Settlement=757,Civic=law,Choice=other,InfluenceCost=0,Boost=0,Discard="None"};
            var sim=new{Seat=3,Frame=f+1,EconomicReadback=1,LawReadback=1,ScienceOfferReadback=1,CivicOfferReadback=1,
                CivicOffers=new{Viewer=3,Updated=f,DisplayModifier=-50000,VisibleChoices=post?[]:new[]{card}},
                OwnLaws=new{Owner=3,Laws=new[]{new{Id=law,Status="Enacted",Choice=keep}}},
                Settlements=new[]{new{Id=757,Status="City",Updated=f,Column=53,Row=15,Output=new{StabilityCurrent=51500,StabilityTarget=post?0:49000}}},
                Balances=new{Money=72000,Influence=98200}};
            return new(14,3,f,76,43,1000,Row(sim),"digest",Row(new{ScienceOfferReadback=1,DetailSchema=3,EconomicReadback=1,
                CivicOfferReadback=1,Seats=new[]{new{Seat=3,Simulation=sim}}}));
        }
        var x=Sim(false);var y=Sim(true);
        string Grade(SimulationWitness a,SimulationWitness b)=>CivicTransition(w,a,b).State;
        check(CivicOfferSchema(x.Snapshot)==1 && CivicOfferSchema(Row(new{}))==0 &&
            CivicOfferSchema(edit(x.Snapshot,n=>n["CivicOfferReadback"]=null))<0 &&
            CivicOfferSchema(edit(x.Snapshot,n=>n["Seats"]![0]!["Simulation"]!["CivicOfferReadback"]=3))<0,"95.schema");
        check(Grade(x,y)=="Match" && Grade(x with{Actual=edit(x.Actual,n=>n.AsObject().Remove("CivicOfferReadback"))},y)=="ContextOnly",
            "95.direct-or-context");
        foreach(var (key,change,want) in new (string,Action<JsonNode>,string)[]{
            ("missing",n=>n["CivicOffers"]=null,"Unavailable"),("clock",n=>n["CivicOffers"]!["Updated"]=405,"Unavailable"),
            ("viewer",n=>n["CivicOffers"]!["Viewer"]=1,"Unavailable"),("quote",n=>n["CivicOffers"]!["DisplayModifier"]=-49000,"Mismatch"),
            ("duplicate",n=>{var a=n["CivicOffers"]!["VisibleChoices"]!.AsArray();a.Add(a[0]!.DeepClone());},"Unavailable"),
            ("alternative",n=>n["CivicOffers"]!["VisibleChoices"]![0]!["Choice"]=keep,"Mismatch"),
            ("law",n=>n["OwnLaws"]!["Laws"]![0]!["Choice"]=other,"Mismatch"),("balance",n=>n["Balances"]!["Money"]=71999,"Mismatch"),
            ("source",n=>n["Settlements"]![0]!["Output"]!["StabilityCurrent"]=0,"Mismatch"),
            ("target",n=>n["Settlements"]![0]!["Output"]!["StabilityTarget"]=0,"Mismatch")})
            check(Grade(x with{Actual=edit(x.Actual,change)},y)==want,"95.source-"+key);
        check(Grade(x,y with{Actual=edit(y.Actual,n=>n["CivicOffers"]=JsonNode.Parse(x.Actual.P("CivicOffers").GetRawText()))})=="Mismatch","95.remains");
    }
}