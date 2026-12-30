using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void LandClaimControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit){
        J Row(object o)=>JsonSerializer.SerializeToElement(o);
        const string kind="OppressingTheFaithful",order="OrderDiplomaticAction",op="WithdrawDemands",act="diplomatic_action";
        var term=new{Index=0,InitiatorEmpireIndex=3,TargetEmpireIndex=2,GrievanceType=kind,Status="Invalid",TargetTerritoryIndex=24,
            TargetGainType="Territory",TargetGainParamName="",MoneyValue=(float?)null,MoneyValueExact=(decimal?)null,
            GrievanceCount=1,ConversionGain=1600,ConversionGainExact=1600,TurnCreated=144,IncomingReference=(string?)null};
        var source=new{Index=3,AggrievedEmpireIndex=3,OffenderEmpireIndex=2,GrievanceType=kind,Status="Active",TargetTerritoryIndex=24,
            TargetGainType="Territory",TargetGainParamName="",MoneyValue=(float?)null,MoneyValueExact=(decimal?)null,LinkedDemandIndex=0,
            MaxDuration=10,IsCurrentlyValid=false,OverridedByDemand=false,Renounced=false,TurnCreated=142};
        var button=new{Action=op,IsAvailable=true,FailureFlags="None",MyWarSupportGainExact=5,MyWarSupportGain=5};
        J View(bool post){
            int f=post?139:136;
            var rel=new{OtherEmpireIndex=2,OtherIsAlive=true,IsAtWar=false,DiplomaticState="Peace",TurnWhenStateBegun=62,
                MyWarSupport=100,TheirWarSupport=92,ExternalTrade=new{TradeFailureFlags=post?"None":"OnGoingCrisis"},
                Conflict=new{ViewerEmpireIndex=3,PartnerEmpireIndex=2,DemandSourcesRead=true,CrisisStatus=post?"None":"OnGoing",
                    HasStalled=false,MustAnswerEnforcedDemand=false,LastRefuserEmpireIndex=(int?)null},
                AvailableActions=post?[]:new[]{button}};
            return Row(new{Meta=new{Turn=147,EmpireIndex=3,GameId="match",LoadId="load",BridgeVersion="0.6.20",
                SandboxFrame=f,IsAlive=true,SeatObservationSequence=post?60:59,CapturedAtUtc=post?"2026-12-27T04:00:02Z":"2026-12-27T04:00:01Z"},
                Economy=new{FixedPointScale=1000,MoneyStock=1009.944M,MoneyStockExact=1009.944M,MoneyStockRaw=1009944},
                UnavailableSections=Array.Empty<string>(),Diplomacy=new{GrievanceViewerEmpireIndex=3,MajorRelations=new[]{rel},
                    Demands=post?[]:new[]{term},Grievances=post?[]:new[]{source}}});
        }
        var ticket=Row(new{ActionId="order",OrderType=order,ActionType=act,Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",
            PostOrderResponseValue=1,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
        string key=ReviewOutgoing(Row(term),3,2,147);
        var w=new ActionWitness(147,3,1,5,139,act,order,Row(new{otherEmpireIndex="2",action=op,review=key}),
            Row(new{empireId=2,action=op}),View(false),View(true),"",null){Primary=ticket};
        var data=TerritorialWithdrawal(w);
        check(TerritoryClaim(w) && OutgoingState(w,false)==null && data is {Slot:0,Region:24,Created:144,Grievance:3,Born:142},
            "98.independent-scope");
        if(data==null)return;
        check(LandReply(data,false).Contains("PublishedStatus=Invalid") && !LandReply(data,false).Contains("territory 24") &&
            LandReply(data,true).Contains("Withdrew the claim to territory 24 (grievance #3, T142).") &&
            LandReply(data,true).Contains("Mine=`100 -> 100`") && !LandReply(data,true).Contains("Money requested"),"98.report");
        check(TerritorialWithdrawal(w with{Primary=edit(ticket,n=>n["PostOrderResponseValue"]=0)})==null &&
            TerritorialWithdrawal(w with{Args=edit(w.Args,n=>n["empireId"]=1)})==null &&
            TerritorialWithdrawal(w with{Parameters=edit(w.Parameters,n=>n["review"]=new string('a',64))})==null,"98.ticket");
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("stale",n=>n["Status"]="Valid"),("money",n=>n["TargetGainType"]="Money"),("region",n=>n["TargetTerritoryIndex"]=12),
            ("sender",n=>n["InitiatorEmpireIndex"]=2),("peer",n=>n["TargetEmpireIndex"]=3),("count",n=>n["GrievanceCount"]=2),
            ("age",n=>n["TurnCreated"]=148),("mixed",n=>n["MoneyValueExact"]=0),("source",n=>n["GrievanceType"]="Other")})
            check(TerritorialWithdrawal(w with{Before=edit(w.Before,n=>change(n["Diplomacy"]!["Demands"]![0]!))})==null,"98.row."+label);
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("peer",n=>n["OffenderEmpireIndex"]=1),("claim",n=>n["LinkedDemandIndex"]=4),("mixed",n=>n["MoneyValue"]=1),
            ("created",n=>n["TurnCreated"]=147),("age",n=>n["MaxDuration"]=0),("status",n=>n["Status"]="Inactive"),
            ("slot",n=>n["Index"]=-1),("valid",n=>n["IsCurrentlyValid"]=true),("waived",n=>n["Renounced"]=true),
            ("ignored",n=>n["OverridedByDemand"]=true),("region",n=>n["TargetTerritoryIndex"]=25)})
            check(TerritorialWithdrawal(w with{Before=edit(w.Before,n=>change(n["Diplomacy"]!["Grievances"]![0]!))})==null,"98.origin."+label);
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("dup",n=>n["Diplomacy"]!["Demands"]!.AsArray().Add(JsonSerializer.SerializeToNode(term))),
            ("origin",n=>n["Diplomacy"]!["Grievances"]!.AsArray().Add(JsonSerializer.SerializeToNode(source))),
            ("clock",n=>n["Meta"]!["SandboxFrame"]=136),("world",n=>n["Meta"]!["WorldSeed"]=4),
            ("funds",n=>n["Economy"]!["MoneyStockRaw"]=1009943),("life",n=>n["Meta"]!["IsAlive"]=false),
            ("proof",n=>n["Diplomacy"]!["MajorRelations"]![0]!["Conflict"]!["DemandSourcesRead"]=false),
            ("crisis",n=>n["Diplomacy"]!["MajorRelations"]![0]!["Conflict"]!["CrisisStatus"]="OnGoing"),
            ("support",n=>n["Diplomacy"]!["MajorRelations"]![0]!["TheirWarSupport"]=97)})
            check(TerritorialWithdrawal(w with{After=edit(w.After,change)})==null,"98.after."+label);
        SimulationWitness Native(bool post){
            int f=post?139:136;
            var active=new{Viewer=3,Target=2,Slot=0,Active=true,Kind=kind,Gain="Territory",Created=144,Count=1,Money=(int?)null,
                Valid=false,StoredValidity=false,EffectiveMoneyValidity=(bool?)null};
            var link=new{Viewer=3,Peer=2,Updated=post?137:9,Since=62,State="Peace",Stalled=false};
            var sim=new{Seat=3,Frame=f+1,PersonalReadback=1,TermReadback=1,EconomicReadback=1,BilateralReadback=1,
                Balances=new{Money=1009944},Partners=new[]{link},OutgoingDemands=post?[]:new[]{active}};
            var other=new{Seat=2,Frame=f+1,BilateralReadback=1,Partners=new[]{link with{Viewer=2,Peer=3}}};
            return new(147,3,f,76,43,1000,Row(sim),"hash",Row(new{Seats=new[]{new{Seat=2,Simulation=other}}}));
        }
        var x=Native(false);var y=Native(true);
        string Check(SimulationWitness start,SimulationWitness end)=>DirectLandWithdrawal(w,start,end).State;
        check(Check(x,y)=="Match" && Check(x,y with{Frame=138})=="Unavailable" &&
            Check(x,y with{Actual=edit(y.Actual,n=>n["OutgoingDemands"]=JsonNode.Parse(x.Actual.P("OutgoingDemands").GetRawText()))})=="Mismatch",
            "98.slot-removed");
        foreach(var (label,change,want) in new (string,Action<JsonNode>,string)[]{
            ("active",n=>n["Active"]=false,"Mismatch"),("target",n=>n["Target"]=1,"Mismatch"),
            ("type",n=>n["Gain"]="Money","Mismatch"),("amount",n=>n["Money"]=0,"Mismatch"),
            ("slot",n=>n["Slot"]=1,"Mismatch"),("date",n=>n["Created"]=143,"Mismatch"),
            ("money-rule",n=>n["EffectiveMoneyValidity"]=false,"Unavailable"),("store",n=>n["StoredValidity"]=true,"Unavailable")})
            check(Check(x with{Actual=edit(x.Actual,n=>change(n["OutgoingDemands"]![0]!))},y)==want,"98.native."+label);
        check(Check(x,y with{Snapshot=edit(y.Snapshot,n=>n["Seats"]![0]!["Simulation"]!["Frame"]=120)})=="Unavailable" &&
            Check(x with{Snapshot=edit(x.Snapshot,n=>n["Seats"]![0]!["Simulation"]!["Partners"]![0]!["State"]="War")},y)=="Mismatch" &&
            Check(x with{Actual=edit(x.Actual,n=>n["Balances"]!["Money"]=1009945)},y)=="Mismatch","98.reciprocal");
    }
}