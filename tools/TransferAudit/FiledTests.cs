using J=System.Text.Json.JsonElement;
using System.Text.Json.Nodes;
using System.Text.Json;
using static Source;
internal sealed partial class Trial
{
    static void FiledTests(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        AlliedTermControls(check,edit);
        const string ca="grievance_action",order="OrderExecuteGrievanceAction";
        J Data(object o)=>JsonSerializer.SerializeToElement(o);
        object Link(int viewer,int peer,string state)=>new{Viewer=viewer,Peer=peer,State=state,Since=145,Updated=440,Stalled=false};
        foreach(bool land in new[]{false,true}){
            string kind=land?"UnderMyInfluence":"NotJoiningWar",gain=land?"Territory":"DiplomaticAction",relation=land?"Peace":"Alliance";
            int me=land?2:0,peer=land?0:3,area=land?39:-1;
            string tag=land?"165.land.":"165.action.";
            object Source(int slot,int birth,int target,int region)=>new{Index=slot,InitiatorEmpireIndex=me,TargetEmpireIndex=target,
                TurnCreated=birth,Status="Valid",GrievanceType=kind,TargetGainType=gain,GrievanceCount=1,TargetTerritoryIndex=region,
                ConversionGain=(int?)null,ConversionGainExact=(int?)null,TargetGainParamName="",MoneyValue=(int?)null,MoneyValueExact=(int?)null,
                IncomingReference=(string?)null};
            int firstPeer=land?peer:1;
            object Existing=Source(0,145,firstPeer,land?40:-1);
            object Required=Source(1,148,peer,area);
            J View(bool done){
                var clock=new{IsAlive=true,GameId="g",LoadId="l",Turn=148,EmpireIndex=me,SandboxFrame=done?469:466,
                    CapturedAtUtc=done?"2026-12-27T11:00:01Z":"2026-12-27T11:00:00Z",BridgeVersion="0.6.20",
                    SeatObservationSequence=done?68:66};
                var selected=new{Index=3,LinkedDemandIndex=done?1:-1,AggrievedEmpireIndex=me,OffenderEmpireIndex=peer,TurnCreated=148,
                    Status="Active",Renounced=false,OverridedByDemand=false,IsCurrentlyValid=true,MaxDuration=10,TargetEntityGuid=(long?)null,
                    GrievanceType=kind,TargetGainType=gain,TargetGainParamName="",TargetTerritoryIndex=area,MoneyValue=(int?)null,MoneyValueExact=(int?)null};
                var conflict=new{ViewerEmpireIndex=me,PartnerEmpireIndex=peer,HasStalled=false,MustAnswerEnforcedDemand=false,
                    LastRefuserEmpireIndex=(int?)null,CrisisStatus=land||done?"OnGoing":"None",DemandSourcesRead=true};
                var other=new{OtherEmpireIndex=peer,IsAtWar=false,OtherIsAlive=true,TurnWhenStateBegun=145,DiplomaticState=relation,Conflict=conflict,
                    ExternalTrade=new{TradeFailureFlags=land||done?"OnGoingCrisis":"None"},MyWarSupport=67,TheirWarSupport=80,
                    AvailableActions=new[]{new{Action="Propose",IsAvailable=false,FailureFlags="OwnerHasDemand"}},
                    GrievanceOpportunities=new[]{new{Action="CreateDemand",GrievanceIndex=3,GrievanceType=kind,TurnObserved=148,IsAvailable=true,FailureFlags="None"}}};
                return Data(new{Meta=clock,UnavailableSections=Array.Empty<string>(),Economy=new{FixedPointScale=1000,MoneyStock=159.588,
                    MoneyStockExact=159.588,MoneyStockRaw=159588},Diplomacy=new{MajorRelations=new[]{other},GrievanceViewerEmpireIndex=me,
                        Grievances=new object[]{selected,new{Index=1,AggrievedEmpireIndex=me,LinkedDemandIndex=0,Status="Active"}},
                        Demands=done?new[]{Existing,Required}:[Existing]}});
            }
            var w=new ActionWitness(148,me,1,7,469,ca,order,
                Data(new{grievanceIndex="3",otherEmpireIndex=peer.ToString(),action="CreateDemand"}),Data(new{action="demand",grievanceId=3,empireId=peer}),
                View(false),View(true),"",null){Primary=Data(new{ActionType=ca,OrderType=order,ActionId="claim",OrderResponse="Valid",PostOrderResponse="Valid",
                    PostOrderResponseValue=1,Succeeded=true,IsTimeout=false,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()})};
            object Entry(int slot,int to,int born)=>new{Viewer=me,Target=to,Created=born,Slot=slot,Count=1,Kind=kind,Gain=gain,
                Active=true,StoredValidity=false,Valid=false,EffectiveMoneyValidity=(bool?)null,Money=(int?)null};
            SimulationWitness Raw(bool done){
                int f=done?469:466;var old=Entry(0,firstPeer,145);
                var current=Data(new{Seat=me,Frame=f+1,TermReadback=1,PersonalReadback=1,BilateralReadback=1,EconomicReadback=1,
                    OutgoingDemands=done?new[]{Entry(1,peer,148),old}:[old],Balances=new{Money=159588},Partners=new[]{Link(me,peer,relation)}});
                J witness=Data(new{Seats=new[]{new{Seat=peer,Simulation=new{Seat=peer,Frame=f+1,BilateralReadback=1,Partners=new[]{Link(peer,me,relation)}}}}});
                return new(148,me,f,76,43,1000,current,"local",witness);
            }
            var x=Raw(false);var y=Raw(true);
            var r=ReadFiledClaim(w)??throw new InvalidDataException("Unbound claim control");
            check(PublicDemand(w) && r.Added.Slot==1 && r.Added.Region==area && FiledTarget(w,x,y).State=="Match",tag+"complete");
            string basic=FiledReply(r,false),rich=FiledReply(r,true);
            check(rich.Contains(land?"Requested territory 39.":"Acceptance and participation remain unconfirmed.") &&
                !basic.Contains("Requested ") && basic.Contains(land?"rows vs E0=`1 -> 2`":"rows vs E3=`0 -> 1`") &&
                basic.Contains("2 linked") && basic.Contains("Observed treasury 159.588 → 159.588"),tag+"amounts");
            static JsonNode D(JsonNode n)=>n["Diplomacy"]!;
            static JsonNode G(JsonNode n)=>D(n)["Grievances"]![0]!;
            static JsonNode R(JsonNode n)=>D(n)["MajorRelations"]![0]!;
            static JsonNode T(JsonNode n)=>D(n)["Demands"]![1]!;
            foreach(var (label,alter) in new (string,Action<JsonNode>)[]{
                ("load",n=>n["Meta"]!["LoadId"]="r"),("viewer",n=>n["Meta"]!["EmpireIndex"]=4),
                ("clock",n=>n["Meta"]!["CapturedAtUtc"]="2026-12-27T11:00:00Z"),("seq",n=>n["Meta"]!["SeatObservationSequence"]=66),
                ("source",n=>G(n)["OffenderEmpireIndex"]=4),("lost",n=>G(n)["LinkedDemandIndex"]=-1),("slot",n=>G(n)["LinkedDemandIndex"]=0),
                ("age",n=>G(n)["TurnCreated"]=147),("frozen",n=>G(n)["IsCurrentlyValid"]=false),
                ("kind",n=>G(n)["GrievanceType"]="Other"),("territory",n=>T(n)["TargetTerritoryIndex"]=42),
                ("missing-area",n=>T(n).AsObject().Remove("TargetTerritoryIndex")),("target",n=>T(n)["TargetEmpireIndex"]=4),
                ("price",n=>T(n)["MoneyValueExact"]=1),("converted",n=>T(n)["ConversionGainExact"]=2),
                ("earlier",n=>T(n)["TurnCreated"]=147),("same-slot",n=>T(n)["Index"]=0),("multi",n=>T(n)["GrievanceCount"]=2),
                ("prior",n=>D(n)["Demands"]![0]!["TurnCreated"]=147),("inactive",n=>T(n)["Status"]="Invalid"),
                ("foreign",n=>T(n)["IncomingReference"]="other"),("stalled",n=>R(n)["Conflict"]!["HasStalled"]=true),
                ("support",n=>R(n)["TheirWarSupport"]=70),("end",n=>R(n)["Conflict"]!["CrisisStatus"]="None"),
                ("balance",n=>n["Economy"]!["MoneyStockRaw"]=159587),("unavailable",n=>n["UnavailableSections"]!.AsArray().Add("Diplomacy"))})
                check(ReadFiledClaim(w with{After=edit(w.After,alter)})==null,tag+"after."+label);
            foreach(var (label,alter) in new (string,Action<JsonNode>)[]{
                ("available",n=>R(n)["GrievanceOpportunities"]![0]!["IsAvailable"]=false),
                ("duplicate",n=>D(n)["Grievances"]!.AsArray().Add(G(n).DeepClone())),
                ("existing",n=>G(n)["LinkedDemandIndex"]=1),("action",n=>R(n)["GrievanceOpportunities"]![0]!["Action"]="Renounce")})
                check(ReadFiledClaim(w with{Before=edit(w.Before,alter)})==null,tag+"before."+label);
            check(ReadFiledClaim(w with{Primary=edit(w.Primary,n=>n["PostOrderResponseValue"]=0)})==null &&
                  ReadFiledClaim(w with{Args=edit(w.Args,n=>n["grievanceId"]=4)})==null,tag+"ticket");
            static JsonNode E(JsonNode n)=>n["OutgoingDemands"]![0]!;
            foreach(var (label,alter) in new (string,Action<JsonNode>)[]{
                ("receiver",n=>E(n)["Target"]=4),("time",n=>E(n)["Created"]=145),("slot",n=>E(n)["Slot"]=0),
                ("gain",n=>E(n)["Gain"]="Money"),("amount",n=>E(n)["Money"]=100),("old",n=>n["OutgoingDemands"]!.AsArray().RemoveAt(1)),
                ("cash",n=>n["Balances"]!["Money"]=159500),("sender-stall",n=>n["Partners"]![0]!["Stalled"]=true),
                ("agreement",n=>n["Partners"]![0]!["State"]="War")})
                check(FiledTarget(w,x,y with {Actual=edit(y.Actual,alter)}).State=="Mismatch",tag+"native."+label);
            static JsonNode Back(JsonNode n)=>n["Seats"]![0]!["Simulation"]!["Partners"]![0]!;
            check(FiledTarget(w,x with {Snapshot=edit(x.Snapshot,n=>Back(n)["Stalled"]=true)},y).State=="Match",tag+"recipient-can-stall");
            check(FiledTarget(w,x,y with {Snapshot=edit(y.Snapshot,n=>Back(n)["Updated"]=441)}).State=="Unavailable",tag+"revision");
            check(FiledTarget(w,x,y with {Snapshot=edit(y.Snapshot,n=>Back(n)["State"]="War")}).State=="Mismatch",tag+"reciprocal-state");
            check(FiledTarget(w,x,y with {Frame=470}).State=="Unavailable" &&
                FiledTarget(w,x with {Actual=edit(x.Actual,n=>n["PersonalReadback"]=0)},y).State=="Unavailable",tag+"missing");
        }
    }
}
