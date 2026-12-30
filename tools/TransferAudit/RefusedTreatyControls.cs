using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void RefusalControls(Action<bool,string> check, Func<J,Action<JsonNode>,J> edit)
    {
        J D(object data)=>JsonSerializer.SerializeToElement(data);
        EnemyAllianceControls(check);
        const string action="grievance_action",native="OrderExecuteGrievanceAction";
        foreach(int me in Enumerable.Range(0,4)){
            int other=(me+1)%4;
            string prefix=$"264.refusal.E{me}.";
            const int turn=82;
            var args=D(new{action="renounce",empireId=other,grievanceId=3});
            var p=D(new{otherEmpireIndex=other.ToString(),action="RenounceGrievance",grievanceIndex="3"});
            J Site(bool done){
                var meta=new{Turn=turn,EmpireIndex=me,EmpireGuid=321+me,GameId="test",LoadId="current",
                    IsAlive=true,NumberOfMajorEmpires=4,SandboxFrame=done?244:241,SeatObservationSequence=done?30:28,
                    CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(done?3:1),BridgeVersion="0.6.20",KnownFameStandings=new[]{new{EmpireIndex=other}}};
                var claim=new{Index=3,GrievanceType="RefusedMyTreaty",AggrievedEmpireIndex=me,OffenderEmpireIndex=other,TurnCreated=turn,
                    MaxDuration=10,TargetGainType="DiplomaticAction",TargetGainParamName="",MoneyValue=(int?)null,MoneyValueExact=(int?)null,
                    ObsoleteGainExact=270,TargetTerritoryIndex=-1,TargetEntityGuid=(ulong?)null,LinkedDemandIndex=-1,
                    Status=done?"Renounced":"Active",Renounced=done,OverridedByDemand=false,IsCurrentlyValid=true};
                var inactive=new{Index=1,AggrievedEmpireIndex=me,OffenderEmpireIndex=other,Status="Renounced",Renounced=true,
                    LinkedDemandIndex=-1,GrievanceType="Trespassing",OverridedByDemand=false};
                object[] opportunities=done?[]:[new{GrievanceIndex=3,GrievanceType="RefusedMyTreaty",Action="RenounceGrievance",
                    TurnObserved=turn,IsAvailable=true,FailureFlags="None"}];
                var relation=new{OtherEmpireIndex=other,OtherIsAlive=true,IsFullyKnown=true,MyWarSupport=60,TheirWarSupport=58,TheirWarSupportKnown=true,
                    DiplomaticState="Peace",TurnWhenStateBegun=72,GrievanceOpportunities=opportunities,
                    Conflict=new{ViewerEmpireIndex=me,PartnerEmpireIndex=other,DemandSourcesRead=true,EffectiveState="Peace"}};
                return D(new{Meta=meta,UnavailableSections=Array.Empty<string>(),Economy=new{FixedPointScale=1000,MoneyStock=44.625m,
                    MoneyStockRaw=44625,MoneyStockExact=44.625m},Diplomacy=new{GrievanceViewerEmpireIndex=me,
                    MajorRelations=new[]{relation},Grievances=new object[]{inactive,claim},Demands=Array.Empty<object>()}});
            }
            var ticket=D(new{ActionId="claim",ActionType=action,OrderType=native,Succeeded=true,IsTimeout=false,
                OutcomeKind=1,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode=(string?)null,
                EngineFailureFlags=Array.Empty<string>(),VerificationMessage="pending"});
            var w=new ActionWitness(turn,me,1,8,244,action,native,p,args,Site(false),Site(true),"",null){Primary=ticket,ExactReceiver=79};
            var r=ReadRenouncedClaim(w);
            check(r is {RefusedTreaty:true,Remaining:0,OtherRows:2,Expiry:270,Money:44.625m},prefix+"observed");
            if(r==null)continue;
            string text=RenunciationReceipt(r);
            ticket=edit(ticket,n=>n["VerificationMessage"]=text[9..]);
            w=w with{Body=text,Primary=ticket};
            J Tool(string content)=>D(new{ToolCallId="claim",ProviderCallSequence=74,
                Delivery=new{Schema=1,BodyChars=content.Length,BodySha256=Digest(content)}});
            bool Delivered(string body)=>RefusalDelivered(w with{Body=body},ticket,Tool(body),r);
            check(Delivered(text) && text.Contains("Type=`RefusedMyTreaty`") && text.Contains("observed delta `0`"),prefix+"exact");
            foreach(string change in new[]{text+" paid",text.Replace("270","0"),text.Replace("44.625","44.626"),
                     text.Replace("RefusedMyTreaty","RefusedMyAgreement"),text.Replace("Renounced.","Paid.")}){
                check(!Delivered(change),prefix+"wrong-text");
                var bad=edit(ticket,n=>n["VerificationMessage"]=change[9..]);
                check(!RefusalDelivered(w with{Body=change,Primary=bad},bad,Tool(change),r),prefix+"resigned");
            }
            check(!RefusalDelivered(w with{ExactReceiver=0},ticket,Tool(text),r) &&
                  !RefusalDelivered(w with{Delivery="LastBatch"},ticket,Tool(text),r),prefix+"no-receiver");
            foreach(string key in new[]{"Status","TargetGainType","OffenderEmpireIndex","Renounced","IsCurrentlyValid",
                    "TargetGainParamName","MaxDuration","LinkedDemandIndex","ObsoleteGainExact","TurnCreated","OverridedByDemand"}){
                J bad=edit(w.After,n=>n["Diplomacy"]!["Grievances"]![1]!.AsObject().Remove(key));
                check(ReadRenouncedClaim(w with{After=bad})==null,prefix+"missing-"+key);
            }
            void Reject(Action<JsonNode> op,string key)=>check(ReadRenouncedClaim(w with{After=edit(w.After,op)})==null,prefix+key);
            Reject(n=>n["Meta"]!["LoadId"]="new","load");
            Reject(n=>n["Meta"]!["EmpireIndex"]=other,"seat");
            Reject(n=>n["Meta"]!["WorldSeed"]=29,"seed");
            Reject(n=>n["Meta"]!["SeatObservationSequence"]=28,"stale");
            Reject(n=>n["Economy"]!["MoneyStockRaw"]=314625,"false-payment");
            Reject(n=>n["Diplomacy"]!["Grievances"]![0]!["Renounced"]=false,"other");
            Reject(n=>n["Diplomacy"]!["MajorRelations"]![0]!["TheirWarSupportKnown"]=false,"obscured");
            Reject(n=>n["Diplomacy"]!["Grievances"]!.AsArray().Add(n["Diplomacy"]!["Grievances"]![1]!.DeepClone()),"duplicate");
            SimulationWitness Raw(bool done){
                int f=done?244:241;
                var g=new{Viewer=me,Peer=other,Slot=3,Observed=turn,Duration=10,Kind="RefusedMyTreaty",Gain="DiplomaticAction",
                    Demand=-1,Superseded=false,Renounced=done};
                return new(turn,me,f,60,42,1000,D(new{Frame=f+1,Seat=me,TermReadback=1,EconomicReadback=1,
                    Balances=new{Money=44625},OutgoingDemands=Array.Empty<object>(),TreatyRefusalReadback=1,
                    OwnTreatyRefusals=new[]{g}}),"local",D(new{TermReadback=1,EconomicReadback=1,TreatyRefusalReadback=1}));
            }
            var a=Raw(false);var b=Raw(true);
            check(RenouncedClaimTarget(w,a,b).State=="Match",prefix+"direct");
            check(RenouncedClaimTarget(w,a,b with{Snapshot=edit(b.Snapshot,n=>n.AsObject().Remove("TreatyRefusalReadback"))}).State=="Unavailable",prefix+"old-sampler");
            foreach(string k in new[]{"Renounced","Kind","Gain","Slot","Viewer","Peer","Demand","Observed","Duration","Superseded"}){
                var diff=edit(b.Actual,n=>n["OwnTreatyRefusals"]![0]!.AsObject().Remove(k));
                check(RenouncedClaimTarget(w,a,b with{Actual=diff}).State!="Match",prefix+"native-"+k);
            }
        }
    }
}
