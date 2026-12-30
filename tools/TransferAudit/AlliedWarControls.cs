using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;

internal sealed partial class Trial
{
    static void AlliedTermControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit){
        J Data(object v)=>JsonSerializer.SerializeToElement(v);
        void C(bool good,string key)=>check(good,"WarClaim."+key);
        J View(int step){
            bool active=step is 1 or 2;
            int frame=new[]{988,991,1189,1193}[step];
            var clock=new{IsAlive=true,GameId="g",LoadId="l",Turn=35,EmpireIndex=3,EmpireGuid=104,
                SandboxFrame=frame,CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame),
                BridgeVersion="0.6.20",NumberOfMajorEmpires=4,WorldWidth=76,WorldHeight=43,WorldWrap=true,
                KnownFameStandings=new[]{new{EmpireIndex=1}},SeatObservationSequence=new[]{113,115,146,148}[step]};
            var card=new{Index=3,LinkedDemandIndex=active?0:-1,AggrievedEmpireIndex=3,OffenderEmpireIndex=1,TurnCreated=35,
                Status="Active",Renounced=false,OverridedByDemand=false,IsCurrentlyValid=true,MaxDuration=10,TargetEntityGuid=(long?)null,
                GrievanceType="NotJoiningWar",TargetGainType="DiplomaticAction",TargetGainParamName="",TargetTerritoryIndex=-1,
                MoneyValue=(int?)null,MoneyValueExact=(int?)null};
            var other=new{Index=4,LinkedDemandIndex=-1,AggrievedEmpireIndex=3,OffenderEmpireIndex=0,TurnCreated=35,
                Status="Active",GrievanceType="AlliedWithMyEnemy",TargetGainType="DiplomaticAction"};
            var term=new{Index=0,InitiatorEmpireIndex=3,TargetEmpireIndex=1,
                TurnCreated=35,Status="Valid",GrievanceType="NotJoiningWar",TargetGainType="DiplomaticAction",GrievanceCount=1,
                TargetTerritoryIndex=-1,ConversionGain=(int?)null,ConversionGainExact=(int?)null,TargetGainParamName="",
                MoneyValue=(int?)null,MoneyValueExact=(int?)null,IncomingReference=(string?)null};
            var crisis=new{ViewerEmpireIndex=3,PartnerEmpireIndex=1,HasStalled=false,MustAnswerEnforcedDemand=false,
                LastRefuserEmpireIndex=(int?)null,CrisisStatus=active?"OnGoing":"None",DemandSourcesRead=true};
            var relation=new{OtherEmpireIndex=1,IsFullyKnown=true,IsAtWar=false,OtherIsAlive=true,TurnWhenStateBegun=30,
                DiplomaticState="Alliance",Conflict=crisis,ExternalTrade=new{TradeFailureFlags=active?"OnGoingCrisis":"TradeLinkSuspended"},
                MyWarSupport=50,TheirWarSupport=56,
                AvailableActions=new object[]{new{Action="ProposeInformationAgreement",IsAvailable=false,FailureFlags=active?"OwnerHasDemand":"None"},
                    new{Action="WithdrawDemands",IsAvailable=active,FailureFlags=active?"None":"OwnerHasNoDemand",
                        MyWarSupportGainExact=active?5:0,MyWarSupportGain=active?5:0}},
                GrievanceOpportunities=step==0?new[]{new{Action="CreateDemand",GrievanceIndex=3,GrievanceType="NotJoiningWar",
                    TurnObserved=35,IsAvailable=true,FailureFlags="None"}}:[]};
            return Data(new{Meta=clock,UnavailableSections=Array.Empty<string>(),
                Economy=new{FixedPointScale=1000,MoneyStock=868.306,MoneyStockExact=868.306,MoneyStockRaw=868306},
                Diplomacy=new{MajorRelations=new[]{relation},GrievanceViewerEmpireIndex=3,
                    Grievances=step==3?new object[]{other}:[card,other],Demands=active?new[]{term}:[]}});
        }
        ActionWitness Order(bool add){
            var left=View(add?0:2);var right=View(add?1:3);
            string kind=add?"grievance_action":"diplomatic_action";
            string order=add?"OrderExecuteGrievanceAction":"OrderDiplomaticAction";
            var args=add?Data(new{empireId=1,grievanceId=3,action="demand"}):Data(new{empireId=1,action="WithdrawDemands"});
            var p=add?Data(new{action="CreateDemand",otherEmpireIndex="1",grievanceIndex="3"}):
                Data(new{action="WithdrawDemands",otherEmpireIndex="1",
                    review=ReviewOutgoing(left.P("Diplomacy").List("Demands").Single(),3,1,35)});
            return new(35,3,1,add?6:16,add?991:1193,kind,order,p,args,left,right,"",null){
                Primary=Data(new{ActionType=kind,OrderType=order,ActionId=add?"open":"close",OrderResponse="Valid",PostOrderResponse="Valid",
                PostOrderResponseValue=1,Succeeded=true,IsTimeout=false,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()})};
        }
        SimulationWitness Sample(int step){
            int frame=new[]{988,991,1189,1193}[step];
            bool active=step is 1 or 2;
            var link=new{Viewer=3,Peer=1,State="Alliance",Since=30,Stalled=false,War=(string?)null,Updated=new[]{907,989,1157,1191}[step]};
            var entry=new{Viewer=3,Target=1,Created=35,Slot=0,Count=1,Kind="NotJoiningWar",Gain="DiplomaticAction",
                Active=true,StoredValidity=false,Valid=false,EffectiveMoneyValidity=(bool?)null,Money=(int?)null};
            var g=new{Viewer=3,Peer=1,Observed=35,Duration=10,Slot=3,Kind="NotJoiningWar",Gain="DiplomaticAction",
                Renounced=false,Superseded=false,Demand=active?0:-1};
            var sim=Data(new{Seat=3,Frame=frame+1,TermReadback=1,PersonalReadback=1,BilateralReadback=1,EconomicReadback=1,
                OwnGrievanceReadback=1,OutgoingDemands=active?new[]{entry}:[],Balances=new{Money=868306},
                Partners=new[]{link},OwnGrievances=step==3?[]:new[]{g}});
            var c=DateTimeOffset.UnixEpoch.AddSeconds(frame);
            var snap=Data(new{Game="g",Load="l",Frame=frame,Turn=35,Version=1,One=1000,Tiles=3268,DetailSchema=3,
                BeganUtc=c.AddMilliseconds(-2),Utc=c.AddMilliseconds(-1),TermReadback=1,PersonalReadback=1,BilateralReadback=1,
                EconomicReadback=1,OwnGrievanceReadback=1,Seats=new[]{new{Seat=3,Simulation=sim}}});
            return new(35,3,frame,76,43,1000,sim,Digest(sim.GetRawText()),snap);
        }
        foreach(bool add in new[]{true,false}){
            string key=add?"Add.":"Close.";
            var w=Order(add);
            var x=Sample(add?0:2);var y=Sample(add?1:3);
            var f=ReadWarClaim(w);
            C(f!=null,key+"read");
            C(f!.Expected.Length==(add?660:526),key+"render."+f.Expected.Length);
            C(add?ReadFiledClaim(w)==null:VerifiedOutgoing(w,false)==null,key+"legacy");
            var game=new Check("GameEffect",35,3,w.Round,w.Frame,WarKey(add),"Match","bound","bound");
            var proof=AlliedTermTarget(w,x,y,[game]);
            C(proof.State=="Match" && proof.OwnAlliedTerm is {StoredValidity:false,PublishedStatus:"Valid",EffectiveMoneyValidity:"NotApplicable"},key+"proof");
            var action=w.Primary.S("ActionId");var before=w.Before.P("Meta");var after=w.After.P("Meta");
            int seq=add?141:170;
            var receipt=w with{Body=f.Expected,ExactReceiver=add?0:174,
                Primary=edit(w.Primary,n=>n["VerificationMessage"]=f.Expected[9..])};
            J Row(ActionWitness r)=>edit(r.Primary,n=>{
                n["Outcome"]="Applied";n["Turn"]=35;n["Round"]=w.Round;n["EmpireIndex"]=3;
                n["SubPhaseIndex"]=1;n["ToolCallId"]=action;n["ReceiptId"]="A";
                n["Parameters"]=JsonNode.Parse(w.Parameters.GetRawText());});
            J Tool(ActionWitness r)=>Data(new{ToolCallId=action,ReceiptId="A",ProviderCallSequence=seq,
                ToolName=add?"grievance":"diplomacy",Turn=35,EmpireIndex=3,Round=w.Round,SubPhaseIndex=1,ArgumentsJson=w.Args.GetRawText(),
                OrderRows=1,VerifiedActions=1,IsEndTurnGate=false,PendingVerification=false,Succeeded=true,
                Observation=new{GameId="g",LoadId="l",Turn=35,EmpireIndex=3,ActionIds=new[]{action},InputFrame=f.Start,ReturnedFrame=w.Frame,
                    Input=new{UnavailableSections=Array.Empty<string>()},Returned=new{UnavailableSections=Array.Empty<string>()}},
                Delivery=new{Schema=1,BodyChars=r.Body.Length,BodySha256=Digest(r.Body),InputFrame=f.Start,ReturnedFrame=w.Frame,
                    InputObservation=before.I("SeatObservationSequence"),ReturnedObservation=after.I("SeatObservationSequence"),
                    InputCapturedAtUtc=before.S("CapturedAtUtc"),ReturnedCapturedAtUtc=after.S("CapturedAtUtc")}});
            void Run(string name,ActionWitness r,bool state,string expected,J? supplied=null,bool duplicate=false){
                var t=supplied??Tool(r);var row=Row(r);
                var audit=new Trial(new TransitControl([row],duplicate?[t,t]:[t]));
                audit.CheckOutbound(r,add);
                bool Ok(string stage)=>audit.checks.Count(z=>z.Stage==stage && z.Status=="Match")==1;
                var direct=AlliedTermTarget(r,x,y,audit.checks.ToArray());
                C(Ok("GameEffect")==state && Ok("FeedbackFacts")==(state && expected=="FullExact") &&
                    (direct.State=="Match")==state && (!state || direct.OwnAlliedTerm?.Receipt==expected),key+"run."+name);
            }
            Run("real",receipt,true,add?"ActionCoreOnly":"FullExact");
            Run("futureExact",receipt with{ExactReceiver=seq+1},true,"FullExact");
            Run("unverified",receipt with{ExactReceiver=0},true,"ActionCoreOnly");
            Run("noBinding",receipt with{ExactReceiver=seq},true,"ActionCoreOnly");
            Run("pending",receipt with{Delivery="Pending",ExactReceiver=0},true,"Unconfirmed");
            Run("differentClock",receipt,false,"",edit(Tool(receipt),n=>n["Delivery"]!["InputObservation"]=40));
            Run("differentViewer",receipt,false,"",edit(Tool(receipt),n=>n["EmpireIndex"]=0));
            Run("anotherAction",receipt,false,"",edit(Tool(receipt),n=>n["ToolCallId"]="forged"));
            Run("doubleTool",receipt,false,"",duplicate:true);
            Run("twice",receipt,false,"",edit(Tool(receipt),n=>n["OrderRows"]=2));
            Run("otherSHA",receipt,true,"Unconfirmed",edit(Tool(receipt),n=>n["Delivery"]!["BodySha256"]=Digest("other")));
            Run("extra",receipt with{Body=receipt.Body+"\nOther"},true,"Unconfirmed");
            Run("extraProof",receipt,true,"Unconfirmed",edit(Tool(receipt),n=>n["Delivery"]!["OrderText"]=new JsonObject()));
            int example=0;
            foreach(var text in new[]{f.Expected.Replace("TradeLinkSuspended","None"),f.Expected.Replace("Valid","Invalid"),
                f.Expected.Replace("NotJoiningWar","AlliedWithMyEnemy"), f.Expected.Replace("868.306","868.307"),
                f.Expected.Replace("Empire #1","Empire #0"),f.Expected.Replace("56","57"),f.Expected+" changed"}){
                Run("rebound"+(++example),receipt with{Body=text,Primary=edit(receipt.Primary,n=>n["VerificationMessage"]=text[9..])},
                    true,"Unconfirmed");
            }
            static JsonNode G(JsonNode n)=>n["Diplomacy"]!["Grievances"]![0]!;
            static JsonNode D(JsonNode n)=>n["Diplomacy"]!["Demands"]![0]!;
            static JsonNode R(JsonNode n)=>n["Diplomacy"]!["MajorRelations"]![0]!;
            void Fail(string name,ActionWitness r)=>C(ReadWarClaim(r)==null,key+name);
            void Active(string name,Action<JsonNode> alter)=>Fail(name,add?w with{After=edit(w.After,alter)}:w with{Before=edit(w.Before,alter)});
            void Empty(string name,Action<JsonNode> alter)=>Fail(name,add?w with{Before=edit(w.Before,alter)}:w with{After=edit(w.After,alter)});
            foreach(string field in new[]{"Index","LinkedDemandIndex","AggrievedEmpireIndex","OffenderEmpireIndex","TurnCreated",
                "Status","Renounced","OverridedByDemand","IsCurrentlyValid","MaxDuration","TargetEntityGuid","GrievanceType",
                "TargetGainType","TargetGainParamName","TargetTerritoryIndex","MoneyValue","MoneyValueExact"})
                Active("missingCard"+field,n=>G(n).AsObject().Remove(field));
            foreach(string field in new[]{"Index","InitiatorEmpireIndex","TargetEmpireIndex","TurnCreated","Status","GrievanceType",
                "TargetGainType","GrievanceCount","TargetTerritoryIndex","ConversionGain","ConversionGainExact","TargetGainParamName",
                "MoneyValue","MoneyValueExact","IncomingReference"})
                Active("missingTerm"+field,n=>D(n).AsObject().Remove(field));
            Active("load",n=>n["Meta"]!["LoadId"]="new");
            Active("time",n=>n["Meta"]!["CapturedAtUtc"]=DateTimeOffset.UnixEpoch.AddSeconds(add?987:1194));
            Active("obs",n=>n["Meta"]!["SeatObservationSequence"]=add?113:148);
            Active("seed",n=>n["Meta"]!["WorldSeed"]=9);
            Active("actorGuid",n=>n["Meta"]!["EmpireGuid"]=103);
            Active("isSuspended",n=>R(n)["ExternalTrade"]!["TradeFailureFlags"]="TradeLinkSuspended");
            Active("noSuspension",n=>R(n)["ExternalTrade"]!["TradeFailureFlags"]="None");
            Active("war",n=>R(n)["IsAtWar"]=true);
            Active("relations",n=>R(n)["DiplomaticState"]="Peace");
            Active("cash",n=>n["Economy"]!["MoneyStockRaw"]=868300);
            Active("paid",n=>D(n)["MoneyValueExact"]=1);
            Active("valid",n=>D(n)["Status"]="Invalid");
            Active("stamp",n=>D(n)["TurnCreated"]=34);
            Active("slot",n=>G(n)["LinkedDemandIndex"]=1);
            Active("otherParty",n=>D(n)["TargetEmpireIndex"]=0);
            Active("additional",n=>n["Diplomacy"]!["Demands"]!.AsArray().Add(D(n).DeepClone()));
            Active("extra",n=>n["Diplomacy"]!["Grievances"]!.AsArray().Add(G(n).DeepClone()));
            Active("otherCard",n=>n["Diplomacy"]!["Grievances"]![1]!["Status"]="Renounced");
            Active("lock",n=>R(n)["AvailableActions"]![0]!["FailureFlags"]="None");
            Active("preview",n=>R(n)["AvailableActions"]![1]!["MyWarSupportGainExact"]=4);
            Empty("ongoing",n=>R(n)["Conflict"]!["CrisisStatus"]="OnGoing");
            Empty("otherFlag",n=>R(n)["ExternalTrade"]!["TradeFailureFlags"]="Unknown");
            Empty("missing",n=>n["Diplomacy"]!.AsObject().Remove("Demands"));
            Empty("support",n=>R(n)["MyWarSupport"]=55);
            Empty("unchecked",n=>R(n)["Conflict"]!.AsObject().Remove("DemandSourcesRead"));
            Fail("badParam",w with{Parameters=edit(w.Parameters,n=>n[add?"grievanceIndex":"review"]=add?"4":Digest("other"))});
            Fail("badTicket",w with{Primary=edit(w.Primary,n=>n["PostOrderResponseValue"]=0)});
            Fail("wrongTool",w with{Args=edit(w.Args,n=>n["empireId"]=0)});
            SimulationWitness RawEdit(SimulationWitness s,Action<JsonNode> change){
                var sim=edit(s.Actual,change);
                return s with{Actual=sim,Snapshot=edit(s.Snapshot,n=>n["Seats"]![0]!["Simulation"]=JsonNode.Parse(sim.GetRawText())),
                    NativeSha256=Digest(sim.GetRawText())};
            }
            void Decline(string name,SimulationWitness first,SimulationWitness second,Check[]? proofs=null)=>
                C(AlliedTermTarget(w,first,second,proofs??[game]).State!="Match",key+"native."+name);
            void BadRaw(string name,Action<JsonNode> change)=>Decline(name,add?x:RawEdit(x,change),add?RawEdit(y,change):y);
            static JsonNode Sent(JsonNode n)=>n["OutgoingDemands"]![0]!;
            static JsonNode Own(JsonNode n)=>n["OwnGrievances"]![0]!;
            foreach(string field in new[]{"Seat","Frame","TermReadback","PersonalReadback","BilateralReadback","EconomicReadback",
                "OwnGrievanceReadback","OwnGrievances","OutgoingDemands","Balances","Partners"})
                BadRaw("absent"+field,n=>n.AsObject().Remove(field));
            foreach(string field in new[]{"Viewer","Target","Created","Slot","Count","Kind","Gain","Active","StoredValidity",
                "Valid","EffectiveMoneyValidity","Money"})
                BadRaw("term"+field,n=>Sent(n).AsObject().Remove(field));
            foreach(string field in new[]{"Viewer","Peer","Observed","Duration","Kind","Gain","Slot","Demand","Renounced","Superseded"})
                BadRaw("card"+field,n=>Own(n).AsObject().Remove(field));
            BadRaw("cardOther",n=>Own(n)["Peer"]=0);
            BadRaw("war",n=>n["Partners"]![0]!["War"]=new JsonObject());
            BadRaw("renounced",n=>Own(n)["Renounced"]=true);
            BadRaw("superseded",n=>Own(n)["Superseded"]=true);
            BadRaw("link",n=>Own(n)["Demand"]=1);
            BadRaw("owner",n=>Sent(n)["Viewer"]=1);
            BadRaw("state",n=>Sent(n)["Active"]=false);
            BadRaw("payment",n=>Sent(n)["Money"]=0);
            BadRaw("computed",n=>Sent(n)["EffectiveMoneyValidity"]=true);
            BadRaw("stored",n=>Sent(n)["Valid"]=true);
            BadRaw("partner",n=>n["Partners"]![0]!["Peer"]=0);
            BadRaw("origin",n=>n["Partners"]![0]!["Since"]=29);
            BadRaw("price",n=>n["Balances"]!["Money"]=868311);
            BadRaw("duplicated",n=>n["OutgoingDemands"]!.AsArray().Add(Sent(n).DeepClone()));
            BadRaw("repeatedCard",n=>n["OwnGrievances"]!.AsArray().Add(Own(n).DeepClone()));
            BadRaw("clock",n=>n["Frame"]=f.Start);
            var mirror=RawEdit(add?y:x,n=>{Sent(n)["Valid"]=true;Sent(n)["StoredValidity"]=true;});
            C(AlliedTermTarget(w,add?x:mirror,add?mirror:y,[game]).OwnAlliedTerm is
                {StoredValidity:true,PublishedStatus:"Valid",EffectiveMoneyValidity:"NotApplicable"},key+"native.mirror");
            Decline("stalePartner",x,RawEdit(y,n=>n["Partners"]![0]!["Updated"]=f.Start));
            Decline("caps",x,y with{Snapshot=edit(y.Snapshot,n=>n["OwnGrievanceReadback"]=0)});
            Decline("digest",x,y with{NativeSha256=Digest("other")});
            Decline("wrongView",x,y with{Snapshot=edit(y.Snapshot,n=>n["Seats"]![0]!["Seat"]=1)});
            Decline("stale",x,y with{Snapshot=edit(y.Snapshot,n=>n["BeganUtc"]=before.S("CapturedAtUtc"))});
            Decline("delayed",x,y with{Snapshot=edit(y.Snapshot,n=>n["Utc"]=DateTimeOffset.UnixEpoch.AddSeconds(w.Frame+1))});
            Decline("load",x,y with{Snapshot=edit(y.Snapshot,n=>n["Load"]="other")});
            Decline("canceled",x,y,[game with{Status="Missing"}]);
            Decline("wrongFrame",x,y,[game with{Frame=game.Frame-1}]);
            Decline("duplicateGame",x,y,[game,game]);
            Decline("wrongClaim",x,y,[game with{Key=WarKey(!add)}]);
            var leftovers=RawEdit(add?x:y,n=>n["OutgoingDemands"]!.AsArray().Add(
                JsonNode.Parse((add?y:x).Actual.List("OutgoingDemands").Single().GetRawText())));
            Decline("residual",add?leftovers:x,add?y:leftovers);
            if(!add)Decline("keptCard",x,RawEdit(y,n=>n["OwnGrievances"]!.AsArray().Add(
                JsonNode.Parse(x.Actual.List("OwnGrievances").Single().GetRawText()))));
        }
        var open=Order(true);var closed=Order(false);
        var pair=new[]{open.After,edit(open.After,n=>{
            n["Meta"]!["SeatObservationSequence"]=121;n["Meta"]!["SandboxFrame"]=1060;
            n["Meta"]!["CapturedAtUtc"]=DateTimeOffset.UnixEpoch.AddSeconds(1060);}),closed.Before};
        var rowIndex=pair.Select((e,i)=>Data(new{Turn=35,Seat=3,Seq=36+i,SandboxFrame=e.P("Meta").I("SandboxFrame"),
            Stage=i==0?"post_settle":"pre_action",ActionId=i==0?"open":"close",Sha256=Digest(e.GetRawText())})).ToArray();
        var start=WarIdentity(open,rowIndex[0],ReadWarClaim(open)!,open.After)!;
        var end=WarIdentity(closed,rowIndex[2],ReadWarClaim(closed)!,closed.Before)!;
        J Page(J row)=>pair[row.I("Seq")-36];
        C(TraceAlliedTerm(start,end,rowIndex,Page) is {Views:3,Frames:3},"path.present");
        C(TraceAlliedTerm(start,end with{Signature=Digest("reused")},rowIndex,Page)==null,"path.reuse");
        C(TraceAlliedTerm(start,end with{Load="other"},rowIndex,Page)==null,"path.load");
        C(TraceAlliedTerm(start,end with{Phase=2},rowIndex,Page)==null,"path.phase");
        C(TraceAlliedTerm(start,end with{Peer=0},rowIndex,Page)==null,"path.contact");
        C(TraceAlliedTerm(start,end,[rowIndex[0],rowIndex[1],rowIndex[1],rowIndex[2]],Page)==null,"path.duplicate");
        int changed=0;
        foreach(var mutate in new Action<JsonNode>[]{
            n=>n["Diplomacy"]!["Grievances"]!.AsArray().Clear(),
            n=>n["Diplomacy"]!["Demands"]!.AsArray().Clear(),
            n=>n["Diplomacy"]!["Grievances"]![0]!["TurnCreated"]=31,
            n=>n["Diplomacy"]!["Demands"]![0]!["TargetEmpireIndex"]=0,
            n=>n["Diplomacy"]!["Demands"]![0]!["GrievanceCount"]=2,
            n=>n["Meta"]!["SeatObservationSequence"]=115,
            n=>n["Meta"]!["EmpireGuid"]=900,n=>n["Meta"]!["EmpireIndex"]=0,n=>n["Meta"]!["LoadId"]="other",
            n=>n["Meta"]!["CapturedAtUtc"]=DateTimeOffset.UnixEpoch,
            n=>n["UnavailableSections"]!.AsArray().Add("Diplomacy")}){
            J Mid(J row)=>row.I("Seq")==37?edit(Page(row),mutate):Page(row);
            C(TraceAlliedTerm(start,end,rowIndex,Mid)==null,"path.changed"+(++changed));
        }
    }
}
