using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void PanelAlertControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        int i=0;
        void Verify(bool value)=>check(value,"250.read-notice."+(++i));
        const string clock="2026-12-27T16:22:00Z",header="[Panel input T19 E1 F77]\n",battle="[Player view T19 E1 F77]\n";
        const string error="ERROR [WrongAbilityPanel] view_panel(tab=\"cultures\") view_panel(tab=\"diplomacy\")";
        const string notice="- Current observations updated\n  - Current seat\n\n";
        const string denied="ERROR [BattlePreviewUnavailable] RequestBattlePreview returned IsValid=false and IsFinished=false.\n"+
            "Own-army observation from the input snapshot T19 E1 F77 (preview F72). armyId=33 has IsLocked=False, MP=unknown. Input frame only.\n"+
            "[BattleCreationEligibility] Visible=true@F72 | Previewable=false | DirectOrderValid=unverified@F72 | GoToOrderValid=unverified | PublicReason=none (boolean-only refusal; engine supplied no reason)";
        object Seal(string piece)=>new{Chars=piece.Length,Sha256=Digest(piece)};
        (J Tool,string Body) Assemble(string head,string lead,string answer,string tab){
            string name=tab==""?"battle_preview":"view_panel";
            string args=tab==""?"{\"armyId\":\"33\",\"maxTurns\":2}":JsonSerializer.Serialize(new{tab,targetId="ability_fx:scientist_science_mode"});
            string s=head+lead+answer;
            return (JsonSerializer.SerializeToElement(new{
                ToolName=name,ToolCallId="read",ArgumentsJson=args,ProviderCallSequence=18,Turn=19,EmpireIndex=1,
                Succeeded=false,ErrorCode=tab==""?"BattlePreviewUnavailable":"WrongAbilityPanel",OrderRows=0,Round=2,
                StateDiffSummary=FirstAlertLine(lead),
                Delivery=new{Schema=1,InputFrame=77,ReturnedFrame=77,InputObservation=91,ReturnedObservation=91,
                    InputCapturedAtUtc=clock,ReturnedCapturedAtUtc=clock,BodyChars=s.Length,BodySha256=Digest(s),
                    PanelAlert=new{Schema=1,ToolDigest=ToolDigest("read",name,args),HeaderChars=head.Length,Leading=Seal(lead),Answer=Seal(answer)}}}),s);
        }
        foreach((string tab,string h) in new[]{("empire",header),("military",battle),("military",header),
            ("rules",""),("",battle),("","")}){
            string response=tab==""?denied:error;
            var (z,text)=Assemble(h,notice,response,tab);
            Verify(PanelAnswer(z,text,out string body)=="Separated" && body==h+response);
            Verify(tab==""?PreviewInputLabel(z,text)=="InputLabelOnly":AbilityLookup(z,text)=="CorrectedRoute");
            var legacy=edit(z,x=>x["Delivery"]!.AsObject().Remove("PanelAlert"));
            Verify(PanelAnswer(legacy,text,out _)=="UnseparatedNotice");
            Verify(tab==""?PreviewInputLabel(legacy,text)=="UnseparatedNotice":AbilityLookup(legacy,text)=="Unbound");
            foreach(string field in new[]{"Leading","Answer","ToolDigest","HeaderChars","Schema"})
                Verify(PanelAnswer(edit(z,x=>x["Delivery"]!["PanelAlert"]!.AsObject().Remove(field)),text,out _)=="InvalidPanelProof");
            foreach(string field in new[]{"InputFrame","ReturnedFrame","InputObservation","ReturnedObservation","InputCapturedAtUtc",
                "ReturnedCapturedAtUtc","BodyChars","BodySha256"})
                Verify(PanelAnswer(edit(z,x=>x["Delivery"]!.AsObject().Remove(field)),text,out _)=="InvalidPanelProof");
            foreach(string prop in new[]{"ToolCallId","Turn","ToolName","Round","EmpireIndex","StateDiffSummary","ArgumentsJson","OrderRows"})
                Verify(PanelAnswer(edit(z,x=>x.AsObject().Remove(prop)),text,out _)=="InvalidPanelProof");
            foreach(string part in new[]{"Leading","Answer"}){
                Verify(PanelAnswer(edit(z,x=>x["Delivery"]!["PanelAlert"]![part]!["Sha256"]=Digest("other")),text,out _)=="InvalidPanelProof");
                Verify(PanelAnswer(edit(z,x=>x["Delivery"]!["PanelAlert"]![part]!["Chars"]=int.MaxValue),text,out _)=="InvalidPanelProof");
            }
            foreach(string bad in new[]{"- ERROR\n\n",notice+notice,"- GoToOrderValid=false\n\n","- [Panel input T19 E1 F77]\n\n",
                "- Own-army observation from the input snapshot\n\n","- notice\n","- No\n\nAnother\n\n"}){
                var corrupt=Assemble(h,bad,response,tab);
                Verify(PanelAnswer(corrupt.Tool,corrupt.Body,out _)=="InvalidPanelProof");
            }
            foreach(string bad in new[]{notice+response,battle+response,response+"\n"+header}){
                var corrupt=Assemble(h,notice,bad,tab);
                Verify(PanelAnswer(corrupt.Tool,corrupt.Body,out _)=="InvalidPanelProof");
            }
            Verify(PanelAnswer(z,text+" extra",out _)=="InvalidPanelProof");
            Verify(PanelAnswer(edit(z,x=>x["Delivery"]!["PanelAlert"]!["Extra"]=1),text,out _)=="InvalidPanelProof");
        }
        foreach(var wrong in new[]{("empire",battle),("empire",""),("rules",header),("",header),("military",header+header),
            ("military",battle.Replace("F77","F78")),("military",header.Replace("E1","E0"))}){
            var forged=Assemble(wrong.Item2,notice,error,wrong.Item1);
            Verify(PanelAnswer(forged.Tool,forged.Body,out _)=="InvalidPanelProof");
        }
    }
}
