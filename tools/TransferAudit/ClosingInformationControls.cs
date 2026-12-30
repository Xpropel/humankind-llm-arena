using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    Trial(TransitControl fixture,J[] syntheticCalls):this(fixture){calls=syntheticCalls;}

    static void ClosingInformationControls(ActionWitness signed,J row,J tool,Action<bool,string> check)
    {
        void C(bool result,string name)=>check(result,"ClosingInfo."+name);
        const string detail=" proposed Information=ScientificAgreement to E2 (then active=ShareVision, reply pending)";
        const string generic="diplomacy verified=1 F506";
        string exact="diplomacy"+detail+" verified=1 F506";
        var w=signed with{Body="",Delivery="LastBatch",ExactReceiver=0};
        string actual="SUCCESS: "+w.Primary.S("VerificationMessage");
        var control=FlagEdit(tool,n=>{n["Delivery"]!["BodySha256"]=Digest(actual);n["Delivery"]!["BodyChars"]=actual.Length;});
        C(ClosingInformation(w,control,row)==detail,"Bound");
        C(ClosingInformation(w,tool,row)=="" && ClosingInformation(signed,control,row)=="","NoEveningAlertOrImmediate");
        C(ClosingInformation(w with{Body=actual},control,row)=="" && ClosingInformation(w with{ExactReceiver=16},control,row)=="","NotSubmittedBody");
        foreach(var (tag,edit) in new (string,Action<JsonNode>)[]{
            ("Source",n=>n["Delivery"]!["BodySha256"]=Digest("other")),("Order",n=>n["OrderRows"]=2),
            ("Signed",n=>n["Delivery"]!["OrderText"]=new JsonObject()),("Receipt",n=>n["ReceiptId"]="other"),
            ("Clock",n=>n["Delivery"]!["ReturnedObservation"]=31),("Invalid",n=>n["PendingVerification"]=true)})
            C(ClosingInformation(w,FlagEdit(control,edit),row)=="",tag);
        var bad=FlagEdit(w.After,n=>n["Diplomacy"]!["MajorRelations"]![0]!["Conflict"]!["Agreement"]!["Status"]="Accepted");
        C(ClosingInformation(w with{After=bad},control,row)=="","NeverAcceptance");
        var accepted=MatchPriorRow([generic],"diplomacy",506,generic,exact);
        C(accepted==(true,false,false),"HistoricalCount");
        C(MatchPriorRow([exact],"diplomacy",506,generic,exact)==(true,true,false),"NewDetail");
        C(MatchPriorRow([exact,generic],"diplomacy",506,generic,exact)==(false,false,true),"Duplicate");
        foreach(var s in new[]{"ShareVision","ScientificAgreement","E2","pending","F506","verified=1"}){
            var wrong=exact.Replace(s,s+"x");
            C(!MatchPriorRow([wrong],"diplomacy",506,generic,exact).Accepted,"Wrong"+s.Replace("=",""));
        }
        J Call(bool end)=>FlagJson(new{CallSequence=end?12:18,Turn=end?30:31,EmpireIndex=0,Round=end?10:1,
            SubPhase=1,SubPhaseIndex=1,CallIndexWithinTurn=end?10:1,PhaseKind="Interactive",FinishReason="tool_calls",
            Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0,
            RequestedModel="fixture",ServedModel="fixture",ReturnedToolDigests=new[]{Digest("fixture")},
            OutputCapExceeded=false,PromptTokens=1,CompletionTokens=1});
        J current=Call(true),next=Call(false);
        var outcome=new Outcome(30,0,10,12,0,"diplomatic_action","diplomacy",506,"Match","Match",
            "LastBatch","LastBatch",true,3,1,0,503,null,null);
        Trial Scope(bool gate=true,bool passage=true,bool result=true,J? later=null,bool skip=false,bool repeated=false){
            J[] stream=skip?[current,FlagEdit(next,n=>n["CallSequence"]=17),later??next]:[current,later??next];
            var t=new Trial(new TransitControl([row],[control]),stream);
            t.NoteClosingInformation(w,control,row);
            if(repeated)t.NoteClosingInformation(w,control,row);
            if(gate)t.gateProofs.Add(new(30,0,400,1,1,"Linked",[new(12,1,"Interactive",10,510,33,"FrameAndObservation",0,"GateDecision","a","b")]));
            t.mixedChecks.Add(new(12,0,"Fixture",true,true,true,true,true));
            t.mixedChecks.Add(new(18,0,"Fixture",true,passage,true,true,passage));
            t.openings[(31,0)]=530;
            if(result)t.directTargets.Add((outcome,new("Match","TermsProposed")));
            t.byAction[(30,0,row.S("ActionId"))]=[outcome];
            return t;
        }
        bool T(Trial t,J? n=null)=>t.EarlierInformation(30,0,506,control,row,n??next)==detail;
        C(T(Scope()),"Future");
        C(!T(Scope(false)) && !T(Scope(passage:false)) && !T(Scope(result:false)),"Gates");
        C(!T(Scope(skip:true)) && !T(Scope(repeated:true)),"NoSkippedOrRepeated");
        var noOpening=Scope();noOpening.openings.Clear();C(!T(noOpening),"Opening");
        foreach(var (tag,edit) in new (string,Action<JsonNode>)[]{
            ("Seat",n=>n["EmpireIndex"]=3),("Turn",n=>n["Turn"]=32),("SubPhase",n=>n["SubPhaseIndex"]=2),
            ("Receiver",n=>n["Round"]=2),("Wake",n=>n["PhaseKind"]="WakeUp"),("Response",n=>n["Succeeded"]=false),
            ("Gap",n=>n["CallIndexWithinTurn"]=2),("Identity",n=>{n["ServedModel"]="other";n["RequestedModel"]="other";})}){
            J altered=FlagEdit(next,edit);C(!T(Scope(later:altered),altered),tag);
        }
        var old=Scope();
        C(old.RememberBoundPrompt(control,[row],506,false) && old.NextReceipt(outcome) && !old.Specific(outcome) &&
            !old.DetailedNext(outcome) && !FullyReturned(outcome),"NoBackfill");
        var fresh=Scope();
        C(fresh.RememberBoundPrompt(control,[row],506,true) && fresh.Specific(outcome) && fresh.DetailedNext(outcome) &&
            !FullyReturned(outcome) && !fresh.RememberBoundPrompt(control,[row],506,true),"FutureHistoricalOnly");
    }
}
