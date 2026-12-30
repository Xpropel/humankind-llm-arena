using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void FrameLabelControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        int n=0;
        void Verify(bool value)=>check(value,"249.frame-label."+(++n));
        const string header="[Player view T19 E1 F67]\n";
        const string verdict="ERROR [BattlePreviewUnavailable] RequestBattlePreview returned IsValid=false and IsFinished=false.";
        const string flag="[BattleCreationEligibility] Visible=true@F72 | Previewable=false | DirectOrderValid=unverified@F72 | GoToOrderValid=unverified | PublicReason=none (boolean-only refusal; engine supplied no reason)";
        const string foot="Own-army observation from the input snapshot T19 E1 F67 (preview F72). armyId=33 has IsLocked=False, MP=unknown. Input frame only. Refresh the military panel for current player observations.";
        const string sample=verdict+"\n"+foot+"\n"+flag;
        const string now="2026-12-27T11:07:50.0000000Z";
        J Tool(string s)=>JsonSerializer.SerializeToElement(new{ToolName="battle_preview",Turn=19,EmpireIndex=1,
            Succeeded=false,ErrorCode="BattlePreviewUnavailable",OrderRows=0,Round=8,
            ArgumentsJson="{\"armyId\":\"33\",\"maxTurns\":2}",
            Delivery=new{Schema=1,InputFrame=67,ReturnedFrame=67,InputObservation=87,ReturnedObservation=87,
                InputCapturedAtUtc=now,ReturnedCapturedAtUtc=now,BodySha256=Digest(s),BodyChars=s.Length}});
        foreach(string prefix in new[]{"",header}){
            var s=prefix+sample;
            foreach(string valid in new[]{s,s.Replace("\n","\r\n"),s.Replace("MP=unknown","MP=0.0")}){
                Verify(PreviewInputLabel(Tool(valid),valid)=="InputLabelOnly");
                Verify(PreviewInputLabel(Tool(valid),valid+" ")=="Unbound");
                Verify(PreviewInputLabel(Tool(valid+" "),valid)=="Unbound");
            }
            foreach(string k in new[]{"InputFrame","InputObservation","InputCapturedAtUtc","ReturnedFrame","ReturnedObservation",
                "ReturnedCapturedAtUtc","Schema","BodySha256","BodyChars"})
                Verify(PreviewInputLabel(edit(Tool(s),j=>j["Delivery"]!.AsObject().Remove(k)),s)=="Unbound");
            foreach(string k in new[]{"Turn","EmpireIndex","Round","ToolName","OrderRows","ErrorCode","Succeeded","ArgumentsJson"})
                Verify(PreviewInputLabel(edit(Tool(s),j=>j.AsObject().Remove(k)),s)=="Unbound");
            foreach(string item in new[]{"true","false","False (Fail)","TRUE"}){
                string altered=s.Replace("GoToOrderValid=unverified","GoToOrderValid="+item);
                Verify(RoutedPreviewAudit(Tool(altered),altered)=="UnvalidatedOrderClaim");
                Verify(PreviewInputLabel(Tool(altered),altered)=="Unbound");
            }
            foreach(string malformed in new[]{s.Replace("armyId=33","armyId=34"),s.Replace("preview F72","preview F71"),
                s.Replace("snapshot T19","snapshot T18"),s.Replace("E1 F67 (","E2 F67 ("),s.Replace("F67 (","F68 ("),
                s.Replace("Input frame only.","Current."),s+"\n"+flag,s+"\n"+foot,s+"\n"+header,s+"\n[Panel input T19 E1 F67]"})
                Verify(PreviewInputLabel(Tool(malformed),malformed)=="Unbound");
        }
        foreach(string wrong in new[]{header+header,header.Replace("T19","T18"),header.Replace("E1","E0"),header.Replace("F67","F68"),
            header.Replace("F67","F067"),header.Replace("Player view","Panel input"),"[Superseded T19 E1 F67]\n"}){
            string altered=wrong+sample;
            Verify(PreviewInputLabel(Tool(altered),altered)=="Unbound");
        }
        const string advice="ERROR [WrongAbilityPanel] view_panel(tab=\"cultures\") view_panel(tab=\"diplomacy\")";
        J Issued(string tab,string s)=>JsonSerializer.SerializeToElement(new{ToolName="view_panel",Turn=19,EmpireIndex=1,
            Succeeded=false,ErrorCode="WrongAbilityPanel",OrderRows=0,Round=8,
            ArgumentsJson=JsonSerializer.Serialize(new{tab,targetId="ability_fx:scientist_science_mode"}),
            Delivery=new{Schema=1,InputFrame=67,ReturnedFrame=67,InputObservation=87,ReturnedObservation=87,
                InputCapturedAtUtc=now,ReturnedCapturedAtUtc=now,BodySha256=Digest(s),BodyChars=s.Length}});
        foreach(string tab in new[]{"empire","military","cities","cultures","events"}){
            string s="[Panel input T19 E1 F67]\n"+advice;
            Verify(AbilityLookup(Issued(tab,s),s)=="CorrectedRoute");
            string fight=header+advice;
            Verify(AbilityLookup(Issued(tab,fight),fight)==(tab=="military"?"CorrectedRoute":"Unbound"));
            foreach(string wrong in new[]{s.Replace("T19","T20"),s.Replace("E1","E0"),s.Replace("F67","F68"),
                s.Replace("F67","F067"),s+"\n"+s,s+"\n"+header,s+"\n[Superseded T19 E1 F67]"}){
                Verify(AbilityLookup(Issued(tab,wrong),wrong)=="Unbound");
            }
            Verify(AbilityLookup(Issued(tab,s),s+" ")=="Unbound");
        }
        string unframed="[Panel input T19 E1 F67]\n"+advice;
        Verify(AbilityLookup(Issued("rules",unframed),unframed)=="Unbound");
        Verify(AbilityLookup(Issued("rules",advice),advice)=="CorrectedRoute");
        string title="## Diplomatic Ability Effect Preview: "+(char)96+"Military"+(char)96+" / "+(char)96+"Train"+(char)96+" (Level=6)";
        J Ability(string q)=>JsonSerializer.SerializeToElement(new{ToolName="view_panel",Succeeded=true,OrderRows=0,
            Delivery=new{InputFrame=6},ArgumentsJson=JsonSerializer.Serialize(new{tab="diplomacy",targetId="ability_fx:"+q})});
        foreach(string action in new[]{"Military:Train","Military:DiplomaticAbility_Train"," military : diplomaticability_train "}){
            var a=Ability(action);
            Verify(AbilityTextControl(a,title)=="RequestedAgreement");
            foreach(string other in new[]{title+"\n"+title,title+"\n"+title.Replace("Train","Other"),
                title.Replace("Train","TrainOther"),title.Replace("Military","Information")})
                Verify(AbilityTextControl(a,other)!="RequestedAgreement");
        }
        foreach(string q in new[]{"Military:DiplomaticAbility_","Military:DiplomaticAbility_DiplomaticAbility_Train","Military:1","Military:Train:Extra"})
            Verify(AbilityTextControl(Ability(q),title)!="RequestedAgreement");
    }
}
