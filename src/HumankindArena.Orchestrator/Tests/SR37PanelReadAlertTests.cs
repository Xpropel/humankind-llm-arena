using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    static void RunPanelReadAlertTests(Action<string,Action> run)
    {
        const string notice="- Current observations updated\n- Current seat";
        run("SR37 read alerts retain the full body and separate the answer after the panel header",()=>{
            foreach(string name in new[]{"view_panel","battle_preview"}){
                var input=FieldView(1);
                input.Meta.IsAlive=true;
                input.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddHours(3);
                input.Meta.SeatObservationSequence=720;
                var call=new LlmToolCall{Id="a",Name=name,ArgumentsJson=name=="view_panel"?
                    "{\"tab\":\"empire\",\"targetId\":\"ability_fx:example\"}":"{\"armyId\":\"33\"}"};
                string text="ERROR [Unavailable] Inspect this panel.";
                var plain=new ToolProcessOutcome(false,text,new(),input,"Unavailable",name);
                var result=plain.PrependReadAlert(notice);
                string body=EmpireTurnToolSession.FramePlayerPanel(call,input,result.Feedback);
                ToolDeliveryProof Proof(string s)=>ToolDeliveryProof.Capture(s,1,input.Meta.Turn,input,input,name,call.ArgumentsJson)!;
                ToolDeliveryProof Capture(ToolProcessOutcome y,string s)=>Proof(s).WithPanelAlert(call,y,input,1,input.Meta.Turn,s);
                var saved=Capture(result,body);
                Assert(saved.PanelAlert is {} split && split.Leading?.Chars==notice.Length+2 &&
                    split.Answer==ReadAlertBoundary.From(text) && split.HeaderChars==body.Length-result.Feedback.Length &&
                    split.HeaderChars>0==(name=="view_panel") && saved.BodyChars==body.Length &&
                    saved.BodySha256==ReadAlertBoundary.From(body).Sha256,"Full answer or boundary missing.");
                Assert(saved.WithPanelAlert(call,plain,input,1,input.Meta.Turn,body).PanelAlert==null,"A stale prefix survived reuse.");
                foreach(string bad in new[]{body+" extra",body.Replace("Current","Previous"),"Unrelated\n"+body,
                    body.Replace("\n\n","\n"),body[1..]})
                    Assert(Capture(result,bad).PanelAlert==null,"Crossed heading or reply.");
                foreach(string fake in new[]{"- ERROR",notice+"\n- GoToOrderValid=true",notice+"\n- [Panel input T2 E1 F70]",
                    notice+"\n\n- Extra","- Own-army observation from the input snapshot"}){
                    var altered=plain.PrependReadAlert(fake);
                    var s=EmpireTurnToolSession.FramePlayerPanel(call,input,altered.Feedback);
                    Assert(Capture(altered,s).PanelAlert==null,"A notice was usable as a result.");
                }
                var reads=new PlayerReadFeedback();
                Assert(reads.Observe(call,false)=="","A first error is not a repeat.");
                string suffix=reads.Observe(call,false);
                Assert(suffix.Length>0 && ToolDeliveryProof.ReadSuffix(suffix,false,name,332),"Unrecognized retry.");
                var tagged=Capture(result,body+suffix);
                Assert(tagged.PanelAlert is {Schema:2,Leading:not null,Following:not null} pieces &&
                    pieces.Following==ReadAlertBoundary.From(suffix) && pieces.Answer==ReadAlertBoundary.From(text),
                    "Second failure swallowed the label.");
                string plainBody=EmpireTurnToolSession.FramePlayerPanel(call,input,text);
                Assert(Capture(plain,plainBody+suffix).PanelAlert is {Schema:2,Leading:null,Following:not null},"Retry-only body.");
                foreach(string extra in new[]{suffix+suffix,suffix+"!",suffix.Replace("2 times","1 times"),suffix.Replace("No order","Order")})
                    Assert(Capture(result,body+extra).PanelAlert==null,"Unexpected retry text.");
                if(name=="view_panel"){
                    string echo="\n[Rechecked. Same displayed values as response 3, F222.]";
                    Assert(ToolDeliveryProof.ReadSuffix(echo,true,name,222) && !ToolDeliveryProof.ReadSuffix(echo,true,name,221) &&
                        !ToolDeliveryProof.ReadSuffix(echo,false,name,225),"Recheck stamp not bounded.");
                }
                Assert(saved.WithPanelAlert(call,result,input,2,input.Meta.Turn,body).PanelAlert==null,"Crossed seat.");
                input.Meta.SeatObservationSequence++;
                Assert(saved.WithPanelAlert(call,result,input,1,input.Meta.Turn,body).PanelAlert==null,"Reissued observation.");
                input.Meta.SeatObservationSequence=null;
                Assert(Capture(result,body).PanelAlert==null,"No observation number.");
            }
        });
    }
}
