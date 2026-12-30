using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void OutgoingControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        var demand=new{Index=3,InitiatorEmpireIndex=2,TargetEmpireIndex=1,TurnCreated=11,GrievanceType="Trespassing",Status="Valid",
            GrievanceCount=1,TargetGainType="Money",TargetGainParamName="",TargetTerritoryIndex=-1,MoneyValue=87,MoneyValueExact=87,
            IncomingReference=(string?)null,ConversionGain=(int?)null,ConversionGainExact=(int?)null};
        foreach(bool add in new[]{true,false}){
            string tag=add?"create.":"withdraw.";
            int turn=add?11:12;
            string action=add?"grievance_action":"diplomatic_action",order=add?"OrderExecuteGrievanceAction":"OrderDiplomaticAction";
            string review=ReviewOutgoing(Data(demand),2,1,turn);
            J Frame(bool post){
                bool live=post==add;
                object g=new{Index=8,AggrievedEmpireIndex=2,OffenderEmpireIndex=1,TurnCreated=9,MaxDuration=12,Status="Active",TargetEntityGuid=(int?)null,
                    IsCurrentlyValid=true,GrievanceType="Trespassing",TargetGainType="Money",MoneyValue=87,MoneyValueExact=87,
                    TargetTerritoryIndex=-1,TargetGainParamName="",LinkedDemandIndex=live?3:-1,Renounced=false,OverridedByDemand=false};
                object side=new{Index=10,AggrievedEmpireIndex=2,OffenderEmpireIndex=1,TurnCreated=9,Status="Active",LinkedDemandIndex=-1};
                var conflict=new{ViewerEmpireIndex=2,PartnerEmpireIndex=1,DemandSourcesRead=true,CrisisStatus=live?"OnGoing":"None",
                    HasStalled=false,MustAnswerEnforcedDemand=false,LastRefuserEmpireIndex=(int?)null};
                var option=new{GrievanceIndex=8,Action="CreateDemand",IsAvailable=true,TurnObserved=9,FailureFlags="None",GrievanceType="Trespassing"};
                object embargo=new{Action="ProposeEconomicalAgreement",IsAvailable=false,FailureFlags="OwnerHasDemand"};
                object withdraw=new{Action="WithdrawDemands",IsAvailable=true,FailureFlags="None",MyWarSupportGain=3,MyWarSupportGainExact=3};
                var peer=new{OtherEmpireIndex=1,IsAtWar=false,OtherIsAlive=true,DiplomaticState="Peace",TurnWhenStateBegun=6,Conflict=conflict,
                    MyWarSupport=52,TheirWarSupport=62,AvailableActions=live?new[]{embargo,withdraw}:[],GrievanceOpportunities=new[]{option},
                    ExternalTrade=new{TradeFailureFlags=live?"OnGoingCrisis":"None"}};
                return Data(new{Meta=new{EmpireIndex=2,IsAlive=true,Turn=turn,BridgeVersion="0.6.20",GameId="g",LoadId="x",
                    SeatObservationSequence=post?52:50,SandboxFrame=post?45:42},UnavailableSections=Array.Empty<string>(),
                    Economy=new{MoneyStockExact=7.25m},Diplomacy=new{GrievanceViewerEmpireIndex=2,MajorRelations=new[]{peer},
                        Demands=live?new[]{demand}:[],Grievances=!add && post?new[]{side}:new[]{g,side}}});
            }
            J primary=Data(new{ActionId="a",ActionType=action,OrderType=order,Succeeded=true,IsTimeout=false,OrderResponse="Valid",
                PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
            var w=new ActionWitness(turn,2,1,7,45,action,order,
                add?Data(new{action="CreateDemand",otherEmpireIndex="1",grievanceIndex="8"}):Data(new{action="WithdrawDemands",otherEmpireIndex="1",review}),
                add?Data(new{action="demand",empireId=1,grievanceId=8}):Data(new{action="WithdrawDemands",empireId=1}),
                Frame(false),Frame(true),"",null){Primary=primary};
            var r=OutgoingState(w,add)??throw new InvalidDataException(tag+"binding");
            string old=ClaimReply(r,false),now=ClaimReply(r,true);
            check(r is {Peer:1,Created:11,Slot:3,Grievance:8,Observed:9,Price:87,Funds:7.25m,Mine:52,Theirs:62} &&
                !old.Contains("Money requested") && now.Contains("Demand#3 Money requested=87 (1 x 87)") &&
                now.Contains("Observed treasury 7.25 → 7.25") && old.Contains("Mine=`52 -> 52`") &&
                (add?now.Contains("Trade flags None → OnGoingCrisis"):now.Contains("preview MyWS=+3") && now.Contains("PublishedStatus=Valid")),tag+"facts");
            JsonNode Dip(JsonNode n)=>n["Diplomacy"]!;
            JsonNode PeerLink(JsonNode n)=>Dip(n)["MajorRelations"]![0]!;
            JsonNode Term(JsonNode n)=>Dip(n)["Demands"]![0]!;
            JsonNode SourceRow(JsonNode n)=>Dip(n)["Grievances"]![0]!;
            foreach(var (name,change) in new (string,Action<JsonNode>)[]{
                ("age",n=>n["Meta"]!["SeatObservationSequence"]=50),("load",n=>n["Meta"]!["LoadId"]="l"),
                ("peer",n=>PeerLink(n)["OtherEmpireIndex"]=3),("funds",n=>n["Economy"]!["MoneyStockExact"]=0),
                ("seat",n=>Dip(n)["GrievanceViewerEmpireIndex"]=1),("seen",n=>PeerLink(n)["Conflict"]!["DemandSourcesRead"]=false),
                ("stall",n=>PeerLink(n)["Conflict"]!["HasStalled"]=true),("trade",n=>PeerLink(n)["ExternalTrade"]!["TradeFailureFlags"]="Other"),
                ("support",n=>PeerLink(n)["TheirWarSupport"]=0),("duplicate",n=>Dip(n)["MajorRelations"]!.AsArray().Add(PeerLink(n).DeepClone()))})
                check(OutgoingState(w with{After=edit(w.After,change)},add)==null,tag+name);
            foreach(var (name,change) in new (string,Action<JsonNode>)[]{
                ("gain",n=>Term(n)["TargetGainType"]="Territory"),("amount",n=>Term(n)["MoneyValueExact"]=1),
                ("slot",n=>Term(n)["Index"]=4),("owner",n=>Term(n)["InitiatorEmpireIndex"]=1),("date",n=>Term(n)["TurnCreated"]=10),
                ("hidden",n=>Term(n)["IncomingReference"]="D"),("count",n=>Term(n)["GrievanceCount"]=2),("linked",n=>SourceRow(n)["LinkedDemandIndex"]=4),
                ("type",n=>SourceRow(n)["GrievanceType"]="War"),("conflict",n=>PeerLink(n)["Conflict"]!["CrisisStatus"]="None"),
                ("rows",n=>Dip(n)["Demands"]!.AsArray().Add(Term(n).DeepClone()))}){
                var z=add?w with{After=edit(w.After,change)}:w with{Before=edit(w.Before,change)};
                check(OutgoingState(z,add)==null,tag+name);
            }
            check(OutgoingState(w with{Args=edit(w.Args,n=>n["empireId"]=3)},add)==null &&
                OutgoingState(w with{Parameters=edit(w.Parameters,n=>n[add?"grievanceIndex":"review"]="wrong")},add)==null &&
                OutgoingState(w with{Primary=edit(primary,n=>n["PostOrderResponseValue"]=0)},add)==null,tag+"request");
            SimulationWitness Stamp(bool post){
                int f=post?45:42;
                var row=new{Viewer=2,Target=1,Kind="Trespassing",Gain="Money",Money=87,Created=11,Count=1,Active=true,Valid=false};
                return new(turn,2,f,76,43,1000,Data(new{Seat=2,Frame=f+1,PersonalReadback=1,Balances=new{Money=7250},
                    Partners=new[]{new{Viewer=2,Peer=1,State="Peace",Since=6,Stalled=false}},
                    OutgoingDemands=post==add?new[]{row}:[]}),"p");
            }
            var a=Stamp(false);var b=Stamp(true);
            check(OutboundTarget(w,a,b,add).State=="Match" && OutboundTarget(w,a,b with{Frame=b.Frame-1},add).State=="Unavailable" &&
                OutboundTarget(w,a with{Actual=edit(a.Actual,n=>n.AsObject().Remove("OutgoingDemands"))},b,add).State=="Unavailable",tag+"scope");
            JsonNode Native(JsonNode n)=>n["OutgoingDemands"]![0]!;
            SimulationWitness Current(SimulationWitness s,bool active)=>s with{Actual=edit(s.Actual,n=>{
                n["TermReadback"]=1;
                if(!active)return;
                Native(n)["Slot"]=3;Native(n)["StoredValidity"]=false;Native(n)["EffectiveMoneyValidity"]=true;
            })};
            var bef=Current(a,!add);var end=Current(b,add);
            check(OutboundTarget(w,bef,end,add).State=="Match",tag+"current.fields");
            check(OutboundTarget(w,bef,b,add).State=="Unavailable",tag+"current.version");
            foreach(var field in new[]{"Slot","StoredValidity","EffectiveMoneyValidity"}){
                var active=add?end:bef;
                var invalid=active with{Actual=edit(active.Actual,n=>Native(n)[field]=null)};
                check(OutboundTarget(w,add?bef:invalid,add?invalid:end,add).State=="Unavailable",tag+"current.missing-"+field);
                var wrong=active with{Actual=edit(active.Actual,n=>Native(n)[field]="true")};
                check(OutboundTarget(w,add?bef:wrong,add?wrong:end,add).State=="Unavailable",tag+"current.type-"+field);
            }
            foreach(var (name,change) in new (string,Action<JsonNode>)[]{
                ("price",n=>Native(n)["Money"]=88),("target",n=>Native(n)["Target"]=0),("inactive",n=>Native(n)["Active"]=false),
                ("since",n=>Native(n)["Created"]=10),("gain",n=>Native(n)["Gain"]="Territory"),("slot",n=>Native(n)["Slot"]=1),
                ("validity",n=>Native(n)["StoredValidity"]=true),("derived",n=>Native(n)["EffectiveMoneyValidity"]=false),
                ("balance",n=>n["Balances"]!["Money"]=7251),("multiple",n=>n["OutgoingDemands"]!.AsArray().Add(Native(n).DeepClone()))}){
                var item=add?b:a;var z=item with{Actual=edit(item.Actual,change)};
                check(OutboundTarget(w,add?a:z,add?z:b,add).State=="Mismatch",tag+"native."+name);
            }
        }
    }
}