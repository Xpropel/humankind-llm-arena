using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Reuse the signed MajorField fixture, including its public target without strategic member ids.
    static void MajorFieldTransitControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> edit,
        ActionWitness w,J order,J tool,SimulationWitness pre,SimulationWitness post,J issued,J received,J sent,J next)
    {
        void Check(bool condition,string label)=>verify(condition,"VisibleMajor.Transit."+label);
        J D(object o)=>JsonSerializer.SerializeToElement(o);
        string Time(int seconds)=>DateTimeOffset.UnixEpoch.AddSeconds(seconds).ToString("O");
        JsonNode Side(JsonNode n,int i)=>n["Seats"]![i]!;
        JsonNode Sim(JsonNode n,int i)=>Side(n,i)["Simulation"]!;
        JsonNode Leg(JsonNode n,int i)=>Sim(n,i)["Travel"]![0]!;
        JsonNode Unit(JsonNode n,int i)=>Leg(n,i)["Units"]![0]!;
        JsonNode Roster(JsonNode n,int i)=>Side(n,i)["OwnArmies"]![0]!;
        JsonNode Member(JsonNode n,int i)=>Roster(n,i)["Members"]![0]!;
        JsonNode Fight(JsonNode n,int i)=>Sim(n,i)["Battles"]![0]!;
        J Readout(SimulationWitness basis,int step)=>edit(basis.Snapshot,n=>{
            if(step==1){
                n["Revision"]=1;n["BeganUtc"]=Time(511);n["Utc"]=Time(512);
            }
            for(int i=0;i<2;i++){
                Sim(n,i)["Armies"]![0]!["OwnerEmpireIndex"]=i+1;
                if(step==0 && i==1){Leg(n,i)["Active"]=true;Leg(n,i)["Destination"]=62;}
                foreach(var u in Leg(n,i)["Units"]!.AsArray()){u!["Health"]=1000;u!["Movement"]=500;}
                foreach(var u in Roster(n,i)["Members"]!.AsArray()){u!["HealthRaw"]=1000;u!["MovementRaw"]=500;}
            }
        });
        SimulationWitness Bound(SimulationWitness basis,J root){
            var actual=root.List("Seats").First().P("Simulation");
            return basis with{Snapshot=root,Actual=actual,NativeSha256=Digest(actual.GetRawText())};
        }
        var left=Readout(pre,0);var middle=Readout(pre,1);var right=Readout(post,2);
        var a=Bound(pre,left);var b=Bound(post,right);var d=ReadDirectField(w,true)!;
        bool Proof(J first,J mid,J last)=>FieldTransitSamples(w,d,Bound(pre,first),Bound(post,last),[first,mid],[last]);
        Check(RevisionFor([left,middle],Stamp(w.Before.P("Meta"),"CapturedAtUtc"))==0 &&
            MajorFieldSamples(w,d,a,b,[left,middle],[right])==null &&
            Proof(left,middle,right),"positive-no-upgrade");
        var stationary=edit(left,n=>{Leg(n,1)["Active"]=false;Leg(n,1)["Destination"]=null;});
        Check(MajorFieldSamples(w,d,Bound(pre,stationary),b,[stationary],[right])!=null &&
            !Proof(stationary,middle,right),"retained-original-positive");
        Check(!FieldTransitSamples(w,d,a,b,[left],[right]),"no-late-read");
        Check(!FieldTransitSamples(w,d,a,b,[middle,left],[right]),"reversed-input");
        Check(!FieldTransitSamples(w,d,a,b,[left,middle,middle],[right]),"extra-earlier");
        Check(!FieldTransitSamples(w,d,a,b,[left,middle],[right,right]),"extra-later");
        Check(!FieldTransitSamples(w,d,Bound(pre,middle),b,[left,middle],[right]),"never-backfill");
        Check(!FieldTransitSamples(w,d,a with{NativeSha256=b.NativeSha256},b,[left,middle],[right]),"hash-pair");
        Check(!FieldTransitSamples(w with{After=edit(w.After,n=>n["Military"]!["VisibleForeignArmies"]![0]!["UnitsTotalCount"]=6)},
            d,a,b,[left,middle],[right]),"public-count");
        Check(!FieldTransitSamples(w with{Before=edit(w.Before,n=>n["Map"]!["ExploredHexTiles"]![1]!["VisibilityState"]="ExploredFogged")},
            d,a,b,[left,middle],[right]),"public-fog");
        Check(!FieldTransitSamples(w with{Before=edit(w.Before,n=>n["Meta"]!["SeatObservationSequence"]=18)},
            d,a,b,[left,middle],[right]),"observation-not-later");
        void Reject(int step,string why,Action<JsonNode> change){
            var reads=new[]{left,middle,right};
            reads[step]=edit(reads[step],change);
            Check(!Proof(reads[0],reads[1],reads[2]),why+"-"+step);
        }
        Reject(0,"attacker-active",n=>{Leg(n,0)["Active"]=true;Leg(n,0)["Destination"]=62;});
        Reject(0,"route-null",n=>Leg(n,1)["Destination"]=null);
        Reject(0,"route-current",n=>Leg(n,1)["Destination"]=17);
        Reject(0,"route-invalid",n=>Leg(n,1)["Destination"]=64);
        Reject(0,"route-string",n=>Leg(n,1)["Destination"]="62");
        Reject(0,"route-stale",n=>Leg(n,1)["Active"]=false);
        Reject(0,"pre-late",n=>n["Utc"]=Time(511));
        Reject(1,"touch-capture",n=>n["BeganUtc"]=Time(510));
        Reject(1,"cross-capture",n=>n["BeganUtc"]=Time(509));
        Reject(1,"precedes-capture",n=>{n["BeganUtc"]=Time(509);n["Utc"]=Time(510);});
        Reject(1,"touch-end",n=>n["Utc"]=Time(538));
        Reject(1,"reverse",n=>n["Utc"]=Time(510));
        Reject(1,"missing-late-clock",n=>n.AsObject().Remove("BeganUtc"));
        Reject(1,"rev-zero",n=>n["Revision"]=0);
        Reject(1,"missing-revision",n=>n.AsObject().Remove("Revision"));
        Reject(1,"wrong-slot",n=>n["Frame"]=52);
        Reject(1,"wrong-game",n=>n["Game"]="Other");
        Reject(1,"reload",n=>n["Load"]="Other");
        Reject(1,"turn",n=>n["Turn"]=36);
        Reject(1,"tiles",n=>n["Tiles"]=63);
        Reject(1,"scale",n=>n["One"]=1);
        Reject(1,"continued",n=>{Leg(n,1)["Active"]=true;Leg(n,1)["Destination"]=62;});
        Reject(1,"empty-seat",n=>n["Seats"]!.AsArray().RemoveAt(1));
        Reject(1,"duplicate-seat",n=>n["Seats"]!.AsArray().Add(Side(n,1).DeepClone()));
        Reject(1,"unmarked-return",n=>Leg(n,1).AsObject().Remove("Destination"));
        Reject(1,"missing-acting",n=>Leg(n,0).AsObject().Remove("Active"));
        Reject(1,"coincident-battle",n=>Sim(n,1)["Battles"]!.AsArray().Add(new JsonObject()));
        Reject(1,"interim-stat",n=>{Unit(n,1)["Movement"]=400;Member(n,1)["MovementRaw"]=400;});
        Reject(1,"interim-health",n=>{Unit(n,0)["Health"]=999;Member(n,0)["HealthRaw"]=999;});
        Reject(1,"peer-on-other-army",n=>{
            var copy=Roster(n,1).DeepClone();copy["Id"]=5099;copy["TileIndex"]=53;
            Side(n,1)["OwnArmies"]!.AsArray().Add(copy);
        });
        Reject(1,"both-members-replaced",n=>{
            Sim(n,1)["Armies"]![0]!["Units"]![0]=201;Unit(n,1)["Id"]=201;Member(n,1)["Id"]=201;
        });
        Reject(1,"member-replaced",n=>{
            Sim(n,1)["Armies"]![0]!["Units"]![0]=399;Unit(n,1)["Id"]=399;Member(n,1)["Id"]=399;
        });
        Reject(1,"hidden-defense",n=>Side(n,0)["VisibleMask"]=Convert.ToBase64String(new byte[]{0,2,0,0,0,0,0,0}));
        Reject(2,"reactivated",n=>{Leg(n,1)["Active"]=true;Leg(n,1)["Destination"]=62;});
        Reject(2,"post-clock",n=>n["Utc"]=Time(541));
        Reject(2,"defense-swap",n=>Fight(n,1)["Role"]="Attacker");
        Reject(2,"other-battle",n=>Fight(n,1)["Id"]=7643);
        Reject(2,"tactical-cell",n=>Fight(n,1)["Units"]![0]!["State"]="Deployed");
        Reject(2,"defense-empty",n=>Fight(n,1)["Units"]=new JsonArray());
        Reject(2,"multiple",n=>Sim(n,1)["Battles"]!.AsArray().Add(Fight(n,1).DeepClone()));
        Reject(2,"no-cleared-flag",n=>Leg(n,1).AsObject().Remove("Destination"));
        for(int i=0;i<2;i++){
            string tag=i==0?"actor":"other";
            Reject(2,tag+"-ready",n=>Fight(n,i)["Controls"]!["Confirmation"]=true);
            Reject(2,tag+"-deployment",n=>Fight(n,i)["Controls"]!["Deployment"]=null);
            Reject(2,tag+"-auto",n=>Fight(n,i)["Controls"]!["Automatic"]=true);
            for(int step=0;step<3;step++){
                Reject(step,tag+"-invisible",n=>Side(n,i)["VisibleMask"]="");
                Reject(step,tag+"-unexplored",n=>Side(n,i)["ExploredMask"]=Convert.ToBase64String(new byte[8]));
                Reject(step,tag+"-inner",n=>Sim(n,i)["Frame"]=51);
                Reject(step,tag+"-owner",n=>Sim(n,i)["Armies"]![0]!["OwnerEmpireIndex"]=3);
                Reject(step,tag+"-geography",n=>Leg(n,i)["Column"]=2);
                Reject(step,tag+"-viewer",n=>Leg(n,i)["Viewer"]=3);
                Reject(step,tag+"-lock",n=>Roster(n,i)["IsLocked"]=step!=2);
                Reject(step,tag+"-health",n=>Member(n,i)["HealthRaw"]=0);
                Reject(step,tag+"-movement",n=>Unit(n,i)["Movement"]=null);
                Reject(step,tag+"-duplicate",n=>Leg(n,i)["Units"]!.AsArray().Add(Unit(n,i).DeepClone()));
            }
        }

        // The source and immediately signed receiver are independent prerequisites.
        J ValidCall(J call)=>edit(call,n=>{n["FinishReason"]="tool_calls";n["PromptTokens"]=100;n["CompletionTokens"]=20;});
        Trial Run(string mode="ok"){
            var source=ValidCall(issued);var target=ValidCall(received);
            var envelope=mode=="tail"?edit(next,n=>n["messages"]![1]!["content"]=w.Body+"\nspoof"):next;
            if(mode=="wrong-seat")target=edit(target,n=>n["EmpireIndex"]=2);
            J[] callsForTest=[source,target];
            var original=mode=="ticket"?edit(order,n=>n["EngagementReceipt"]="12342222333344445555666677778888"):order;
            var observed=mode=="observation"?edit(tool,n=>n["Delivery"]!["InputObservation"]=16):tool;
            var tr=new Trial(new TransitControl([original],[observed]),callsForTest);
            tr.mixedChecks.Add(new(24,1,"Fixture",true,true,true,true,mode!="source"));
            tr.mixedChecks.Add(new(25,1,"Fixture",true,true,true,true,mode!="receiver"));
            if(mode!="no-reader")tr.JoinReader(observed,source,target,callsForTest,[observed],envelope);
            if(DetectMajorEcho(source,target,callsForTest,sent,envelope,[observed],observed,
               [envelope.List("messages").Last()],w.Body,80) is {} echo)tr.majorFieldEchoes[observed]=echo;
            tr.RememberAttempt(original,observed,1,0,1,w.Body,w.Delivery);
            tr.checks.AddRange([new("OrderReceipt",35,1,10,-1,w.Kind,"Match","",""),
                new("ExecutionPair",35,1,10,54,w.Kind,"Match","",""),new("ActionFrames",35,1,10,54,w.Kind,"Match","",""),
                new("OrderReceipt",35,1,10,54,w.Kind+".Execution","Match","","")]);
            var x=D(new{Sha256=Digest("pre"),SandboxFrame=51});var y=D(new{Sha256=Digest("post"),SandboxFrame=54});
            tr.directByView.Add(x.S("Sha256"),a);tr.directByView.Add(y.S("Sha256"),b);
            tr.revisions[(35,51)]=[left,middle];tr.revisions[(35,54)]=[right];
            tr.CheckBattleCreation(w,w.Primary,original,observed);
            var assessed=tr.RecordFieldOpening(original,observed,w,tr.DirectResult(w,x,y,tr.checks.ToArray()));
            tr.RecordOutcome(original,observed,0,0,w.Delivery,w.Body,assessed);
            return tr;
        }
        var ok=Run();
        J Frozen(Trial t)=>D(new{t.checks,t.outcomes,Direct=t.TargetEvidence(),Source=t.MajorFieldReport()});
        string before=Frozen(ok).GetRawText();
        var report=D(ok.MajorFieldTransitReport());
        Check(report.B("DiagnosticOnly") && report.I("NewDirectCredit")==0 && report.I("NewReceiptCredit")==0 &&
            report.List("Rows").ToArray() is [var row] && row.I("Call")==24 && row.I("Receiver")==25 &&
            row.I("StartObservation")==17 && row.I("EndObservation")==18 &&
            row.B("SourceSigned") && row.B("ReceiverSigned") && FieldFalse(row,"OutcomeVerified") &&
            FieldFalse(row,"ArrivalVerified") && FieldFalse(row,"RouteCauseVerified"),"signed-operator-only");
        Check(ok.directTargets.Single().Evidence is {State:"Unavailable",Evidence:"NoBoundVisibleFieldPair",
                PeerBefore:null,PeerAfter:null} && ok.outcomes.Single() is {State:"Match",Returned:"Match",Receipt:"FullBody"} &&
            ok.majorEvents.Single() is {Receiver:25,OwnerPair:false} &&
            before==Frozen(ok).GetRawText(),"no-score-change");
        Check(!new[]{"5002","301","7642","62",order.S("EngagementReceipt"),order.S("ReceiptId"),a.NativeSha256,b.NativeSha256,
                "Destination","Example"}.Any(value=>report.GetRawText().Contains(value,StringComparison.Ordinal)),"no-private-rows");
        foreach(string mode in new[]{"ticket","source","receiver","observation","no-reader","wrong-seat","tail"})
            Check(!D(Run(mode).MajorFieldTransitReport()).List("Rows").Any(),"requires-"+mode);
        ok.fieldTransitMarks.AddRange(ok.fieldTransitMarks.ToArray());
        Check(!D(ok.MajorFieldTransitReport()).List("Rows").Any(),"ambiguous-call");
        var missing=Run();missing.directTargets.Clear();
        Check(!D(missing.MajorFieldTransitReport()).List("Rows").Any(),"requires-original-result");
    }
}
