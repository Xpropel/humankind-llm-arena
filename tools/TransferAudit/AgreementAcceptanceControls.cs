using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void AgreementAcceptanceControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit,
        ActionWitness source,SimulationWitness start,SimulationWitness end)
    {
        string[] beforeLevels=["Skirmish","LuxuryTrade","ClosedBorder","ShareMaps"];
        string[] afterLevels=["JoinBattle","FreeTrade","OpenBorder","ShareVision"];
        for(int choice=0;choice<4;choice++){
            void Test(bool ok,string key)=>check(ok,"refusal.accept."+choice+"."+key);
            void Fill(JsonNode o,bool post){
                for(int i=0;i<4;i++)o[AllianceTopics[i]]=post && i==choice?afterLevels[i]:beforeLevels[i];
            }
            JsonNode Relation(JsonNode v)=>v["Diplomacy"]!["MajorRelations"]![0]!;
            JsonNode RequestRow(JsonNode v)=>v["Diplomacy"]!["Demands"]![0]!;
            J View(J initial,bool post)=>edit(initial,x=>{
                x["Meta"]!["EmpireGuid"]=112;
                x["Meta"]!["NumberOfMajorEmpires"]=4;
                x["Diplomacy"]!["GrievanceViewerEmpireIndex"]=source.Seat;
                x["Diplomacy"]!["MajorRelations"]!.AsArray().RemoveAt(1);
                var row=Relation(x);
                row["DiplomaticState"]="Peace";row["TheirWarSupportKnown"]=true;
                row["PendingAgreementProposition"]=null;row["Conflict"]!["HasStalled"]=false;
                row["ExternalTrade"]!["TradeFailureFlags"]=post?"None":"OnGoingCrisis";
                row["AvailableActions"]![0]!["DestinationState"]="Peace";
                Fill(row["CurrentLevels"]!,post);
                if(!post){
                    var term=RequestRow(x);
                    term["GrievanceType"]="RefusedMyAgreement";term["WarScoreCost"]=null;term["WarScoreCostExact"]=null;
                }
            });
            var first=View(source.Before,false);var last=View(source.After,true);
            string review=ResponseReview(first.P("Diplomacy").List("Demands").ToArray(),source.Seat,0,source.T,"AcceptDemands");
            var w=source with{Before=first,After=last,Parameters=edit(source.Parameters,n=>n["review"]=review)};
            JsonNode Remote(JsonNode n)=>n["Seats"]![1]!["Simulation"]!;
            JsonNode Target(JsonNode n)=>n["Partners"]![0]!;
            JsonNode Active(JsonNode n)=>Remote(n)["OutgoingDemands"]![0]!;
            SimulationWitness Native(SimulationWitness v,bool post){
                void Set(JsonNode n){
                    var partner=Target(n);
                    partner["State"]="Peace";partner["Stalled"]=false;
                    Fill(partner["Levels"]!,post);
                }
                var own=edit(v.Actual,n=>{
                    n["Partners"]!.AsArray().RemoveAt(1);
                    n["PersonalReadback"]=1;n["TermReadback"]=1;n["OutgoingDemands"]=new JsonArray();Set(n);
                });
                var root=edit(v.Snapshot,n=>{
                    n["BeganUtc"]=Stamp(v.Snapshot,"Utc")!.Value.AddMilliseconds(-1);
                    n["Seats"]![0]!["Simulation"]=JsonNode.Parse(own.GetRawText());
                    Set(Remote(n));
                    if(!post)Active(n)["Kind"]="RefusedMyAgreement";
                });
                return v with{Actual=own,Snapshot=root};
            }
            var a=Native(start,false);var b=Native(end,true);
            var rule=ReadClosure(w);
            Test(rule!=null && AgreementClosure(rule),"bind");
            if(rule==null)continue;
            const string evidence="IncomingDemandClearedAndOneAgreementLevelChanged";
            Test(ClosureTarget(w,a,b) is {State:"Match",Evidence:evidence},"both-sides");
            string legacy=AgreementAcceptanceText(w,rule,false),current=AgreementAcceptanceText(w,rule,true);
            ActionWitness Signed(string text)=>w with{Body=text,
                Primary=edit(w.Primary,n=>n["VerificationMessage"]=text[9..])};
            Test(AgreementAcceptanceReceipt(Signed(legacy),rule)=="DemandAndCrisisOnly","old-message");
            Test(AgreementAcceptanceReceipt(Signed(current),rule)=="Match","specific-message");
            Test(current.Contains($"{AllianceTopics[choice]} {beforeLevels[choice]} -> {afterLevels[choice]}.") &&
                current.Contains("Observed F12 -> F15") && current.Contains("preview was +10."),"detail");
            foreach(string bad in new[]{current+" ",current+"\n"+current,current.Replace("F12","F11"),
                current.Replace("F15","F16"),current.Replace("preview was +10","preview was +1"),
                current.Replace(afterLevels[choice],"Other"),legacy+" accepted."})
                Test(AgreementAcceptanceReceipt(Signed(bad),rule)=="Mismatch","altered-result");
            Test(AgreementAcceptanceReceipt(Signed(legacy) with{Body=current},rule)=="Unverified","changed-body");
            Test(AgreementAcceptanceReceipt(Signed(current) with{Delivery="Pending"},rule)=="Pending","unreceived");
            void Invalid(ActionWitness bad,string label)=>Test(ReadClosure(bad)==null &&
                ClosureTarget(bad,a,b).State!="Match",label);
            void Pre(Action<JsonNode> change,string label)=>Invalid(w with{Before=edit(first,change)},label);
            void Post(Action<JsonNode> change,string label)=>Invalid(w with{After=edit(last,change)},label);
            Pre(n=>RequestRow(n)["IncomingReference"]=Digest("wrong"),"other-selection");
            Pre(n=>RequestRow(n)["Index"]=0,"other-local-id");
            Pre(n=>RequestRow(n)["GrievanceCount"]=2,"multi-grievance");
            Pre(n=>RequestRow(n)["MoneyValueExact"]=0,"cash");
            Pre(n=>RequestRow(n)["WarScoreCost"]=1,"war-price");
            Pre(n=>RequestRow(n)["TargetGainParamName"]="extra","private-target");
            Pre(n=>RequestRow(n)["TurnCreated"]=2,"expired");
            Pre(n=>Relation(n)["Conflict"]!["DemandSourcesRead"]=false,"unknown-terms");
            Pre(n=>Relation(n)["Conflict"]!["CrisisStatus"]="None","no-crisis");
            Pre(n=>Relation(n)["AvailableActions"]![0]!["MyWarSupportGain"]=99,"other-preview");
            Post(n=>Relation(n)["CurrentLevels"]![AllianceTopics[choice]]=beforeLevels[choice],"missing-change");
            Post(n=>Relation(n)["CurrentLevels"]![AllianceTopics[(choice+1)%4]]=afterLevels[(choice+1)%4],"second-change");
            Post(n=>Relation(n)["CurrentLevels"]![AllianceTopics[choice]]="Unknown","unpublished");
            Post(n=>Relation(n)["AvailableActions"]![0]!["FailureFlags"]="None","no-response-marker");
            Post(n=>Relation(n)["TheirWarSupportKnown"]=false,"hidden-support");
            Post(n=>Relation(n)["MyWarSupport"]=65,"immediate-gain");
            Post(n=>Relation(n)["Conflict"]!["HasStalled"]=true,"stalled");
            Post(n=>n["Diplomacy"]!["GrievanceViewerEmpireIndex"]=0,"foreign-viewer");
            Post(n=>n["Meta"]!["EmpireGuid"]=221,"owner-drift");
            Post(n=>n["Diplomacy"]!["Demands"]=JsonNode.Parse(first.At("Diplomacy.Demands").GetRawText()),"still-active");
            Invalid(w with{Primary=edit(w.Primary,n=>n["Succeeded"]=false)},"failed-order");
            Invalid(w with{Parameters=edit(w.Parameters,n=>n["review"]=Digest("other"))},"bad-review");
            void BeforeRaw(Action<JsonNode> change,string label)=>
                Test(ClosureTarget(w,a with{Snapshot=edit(a.Snapshot,change)},b).State!="Match",label);
            void AfterRaw(Action<JsonNode> change,string label)=>
                Test(ClosureTarget(w,a,b with{Snapshot=edit(b.Snapshot,change)}).State!="Match",label);
            BeforeRaw(n=>Active(n)["Kind"]="NotJoiningWar","wrong-native-kind");
            BeforeRaw(n=>Active(n)["Gain"]="Money","wrong-native-gain");
            BeforeRaw(n=>Active(n)["Viewer"]=1,"wrong-native-seat");
            BeforeRaw(n=>Active(n)["Created"]=source.T-1,"wrong-native-age");
            BeforeRaw(n=>Active(n)["Valid"]=true,"inconsistent-validity");
            BeforeRaw(n=>Remote(n)["OutgoingDemands"]!.AsArray().Add(Active(n).DeepClone()),"duplicated-term");
            AfterRaw(n=>Remote(n)["OutgoingDemands"]=JsonNode.Parse(a.Snapshot.P("Seats")[1].At("Simulation.OutgoingDemands").GetRawText()),"native-active");
            AfterRaw(n=>Target(Remote(n))["Levels"]![AllianceTopics[choice]]=beforeLevels[choice],"peer-unconfirmed");
            AfterRaw(n=>Target(Remote(n))["Updated"]=9,"stale-update");
            AfterRaw(n=>n["BeganUtc"]=Stamp(w.Before.P("Meta"),"CapturedAtUtc")!.Value,"overlap");
            AfterRaw(n=>Remote(n)["Frame"]=99,"other-clock");
            Test(ClosureTarget(w,a,b with{Actual=edit(b.Actual,n=>Target(n)["Levels"]![AllianceTopics[choice]]=beforeLevels[choice])}).State!="Match","wrong-actor-level");
        }
    }
}
