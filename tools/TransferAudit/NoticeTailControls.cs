using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void NoticeTailControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        int n=0;
        void Verify(bool value)=>check(value,"250.read-tail."+(++n));
        const string now="2026-12-27T12:00:00Z";
        const string notice="- Current observations updated\n  - Current seat\n\n";
        const string error="ERROR [WrongAbilityPanel] view_panel(tab=\"cultures\") view_panel(tab=\"diplomacy\")";
        const string failure="\nThis exact read has failed 2 times in this player session. Check the named input or refresh the relevant panel before repeating it. No order was sent by this read.";
        const string same="\n[Rechecked. Same displayed values as response 3, F70.]";
        const string title="## Diplomatic Ability Effect Preview: \x60Information\x60 / \x60ScientificAgreement\x60 (Level=2)";
        const string head="[Panel input T19 E1 F77]\n";
        static J Node(object value)=>JsonSerializer.SerializeToElement(value);
        object Seal(string s)=>new{Chars=s.Length,Sha256=Digest(s)};
        (J Tool,string Text) Record(bool success,string prefix,string reply,string tail,bool tagged){
            string args=success?"{\"tab\":\"diplomacy\",\"targetId\":\"ability_fx:Information:ScientificAgreement\"}":
                "{\"tab\":\"rules\",\"targetId\":\"ability_fx:scientist_science_mode\"}";
            string header=success?head:"",s=header+prefix+reply+tail;
            var tag=Node(new{Schema=2,ToolDigest=ToolDigest("c","view_panel",args),HeaderChars=header.Length,
                Leading=Seal(prefix),Answer=Seal(reply),Following=Seal(tail)});
            if(prefix=="")tag=edit(tag,x=>x.AsObject().Remove("Leading"));
            var a=Node(new{ToolName="view_panel",ToolCallId="c",Succeeded=success,OrderRows=0,Round=6,Turn=19,EmpireIndex=1,
                ErrorCode=success?"":"WrongAbilityPanel",StateDiffSummary=FirstAlertLine(prefix+reply),
                ArgumentsJson=args,Delivery=new{Schema=1,BodySha256=Digest(s),BodyChars=s.Length,InputFrame=77,ReturnedFrame=77,
                    InputObservation=250,ReturnedObservation=250,InputCapturedAtUtc=now,ReturnedCapturedAtUtc=now,PanelAlert=tag}});
            if(!tagged)a=edit(a,x=>x["Delivery"]!.AsObject().Remove("PanelAlert"));
            return (a,s);
        }
        foreach(bool success in new[]{false,true}){
            string reply=success?title:error;
            string expected=success?"RequestedAgreement":"CorrectedRoute";
            string tail=success?same:failure;
            var (plain,baseText)=Record(success,"",reply,"",false);
            Verify(AbilityLookup(plain,baseText)==expected);
            foreach(string field in new[]{"ReturnedObservation","InputObservation","InputCapturedAtUtc","ReturnedCapturedAtUtc",
                "BodyChars","BodySha256","InputFrame","ReturnedFrame","Schema"}){
                Verify(AbilityLookup(edit(plain,x=>x["Delivery"]!.AsObject().Remove(field)),baseText)=="Unbound");
            }
            var (old,oldText)=Record(success,notice,reply,"",false);
            Verify(AbilityLookup(old,oldText)=="Unbound");
            Verify(AbilityLookup(edit(old,x=>x.AsObject().Remove("StateDiffSummary")),oldText)=="Unbound");
            Verify(AbilityLookup(edit(old,x=>x["StateDiffSummary"]="different"),oldText)=="Unbound");
            foreach(string prefix in new[]{"",notice}){
                var (tool,full)=Record(success,prefix,reply,tail,true);
                Verify(PanelAnswer(tool,full,out string displayed)=="Separated" && displayed==(success?head:"")+reply);
                Verify(AbilityLookup(tool,full)==expected);
                foreach(string part in new[]{"Answer","Following","Schema","ToolDigest","HeaderChars"})
                    Verify(AbilityLookup(edit(tool,x=>x["Delivery"]!["PanelAlert"]!.AsObject().Remove(part)),full)=="Unbound");
                foreach(string k in new[]{"Chars","Sha256"}){
                    Verify(PanelAnswer(edit(tool,x=>x["Delivery"]!["PanelAlert"]!["Following"]!.AsObject().Remove(k)),full,out _)=="InvalidPanelProof");
                }
                foreach(string altered in new[]{tail+" suffix",tail+tail,tail.TrimStart(),success?failure:same,
                    same.Replace("F70","F78"),same.Replace("response 3","response 6"),
                    failure.Replace("2 times","1 times"),failure.Replace("2 times","02 times"),failure.Replace("No order","Order")}){
                    var (bad,s)=Record(success,prefix,reply,altered,true);
                    Verify(PanelAnswer(bad,s,out _)=="InvalidPanelProof" && AbilityLookup(bad,s)=="Unbound");
                }
            }
        }
    }
}
