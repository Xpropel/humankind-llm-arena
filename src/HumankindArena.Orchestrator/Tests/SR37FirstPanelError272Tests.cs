using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;
using Compactor=HumankindArena.Orchestrator.Llm.ToolOutputContinuationCompactor;
using Session=HumankindArena.Orchestrator.EmpireTurnToolSession;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunFirstPanelError272(Action<string,Action> run)
    {
        bool patched=true;
        // Production formatter + a local synthetic response, with no client or transport.
        static (EmpireCompleteHumanView View,ToolProcessOutcome Result) Page()
        {
            var v=BuildBaseEra1View();var m=v.Meta;
            m.EmpireIndex=1;m.EmpireGuid=91;m.Turn=28;m.SandboxFrame=32;m.IsAlive=true;
            m.GameId="synthetic";m.LoadId="local";m.WorldSeed=null;m.BridgeVersion="0.6.20";m.NumberOfMajorEmpires=4;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch;m.SeatObservationSequence=93;m.ObservationSequence=25;
            v.Settlements=[new(){SettlementGuid=1301,Status="City",StabilityTarget=72,Fortification=2,
                GrowthNet=0,FoodProduced=6,LiveMeasures=new(){ProductionNetAfterAffinityBonusesExact=2,
                    ScienceNetAfterAffinityBonusesExact=3,ExactYields=new(){Money=1,Industry=2,Science=3}},
                Workplaces=[new(){WorkplaceType="Food",GainPerPopulation=1},new(){WorkplaceType="Industry",GainPerPopulation=2},
                    new(){WorkplaceType="Science",GainPerPopulation=3},new(){WorkplaceType="Money",GainPerPopulation=4}]}];
            var result=LiveEmpirePreviewPanel.ReadAsync(v,1,28,"cities","1301:prop:StationedUnitsCount",null,
                (q,_,_)=>Task.FromResult<NativeEmpireQueryResponse?>(new(){Selection=q,SandboxFrame=32,
                    Succeeded=false,RequestStatus=EmpirePreviewChecks.UnknownPropertyNameStatus,PropertyBreakdown=new(){
                        EntityGuid=1301,PropertyName=q.PropertyName,AvailablePropertyNames=PlayerPropertyCatalog.Read(v,1301).Options()}}),
                default).GetAwaiter().GetResult();
            Assert(!result.Succeeded && result.ErrorCode=="UnknownPropertyName" &&
                result.Feedback.StartsWith("[Panel page 1/1]\nERROR [UnknownPropertyName]: ",StringComparison.Ordinal) &&
                result.Feedback.Contains("1301:prop:PublicOrderTarget"),"the read surface changed");
            return (v,result);
        }

        static void Check(PromptBudgetPolicy policy,string variant,bool keep)
        {
            var (v,outcome)=Page();
            var call=new LlmToolCall{Id="panel",Name="view_panel",
                ArgumentsJson="""{"tab":"cities","targetId":"1301:prop:StationedUnitsCount"}"""};
            var original=Session.FramePlayerPanel(call,v,outcome.Feedback);
            Assert(original.StartsWith("[Panel input T28 E1 F32]\n",StringComparison.Ordinal) &&
                original.Length>600 && original.Length<8000,"expected a genuine legacy-size error page");
            // Stress the large policy using a synthetic long page, in addition to the unmodified formatter control.
            if(policy.IsHighCapacity && variant!="unextended")
                outcome=outcome with{Feedback=outcome.Feedback+"\n"+new string('x',8100)};
            if(variant=="quoted")outcome=outcome with{Feedback="Catalog\n"+outcome.Feedback};
            if(variant=="double")outcome=outcome with{Feedback=outcome.Feedback+"\n[Panel page 1/1]\nERROR [X]: x"};
            if(variant=="falsePage")outcome=outcome with{Feedback=outcome.Feedback.Replace("1/1","1/2")};
            if(variant=="success")outcome=outcome with{Succeeded=true};
            var text=Session.FramePlayerPanel(call,v,outcome.Feedback);
            var receipt=ToolDeliveryProof.Capture(text,1,28,v,v,call.Name,call.ArgumentsJson)!;
            Assert(receipt.HasFullBody(text),"missing synthetic receipt");
            var line=new ToolCallAuditLine{EmpireIndex=1,Turn=28,Round=3,ProviderCallSequence=7,OrderRows=0,
                Delivery=receipt,ToolName=call.Name,ToolCallId=call.Id,ArgumentsJson=call.ArgumentsJson,
                ErrorCode=outcome.ErrorCode,Succeeded=outcome.Succeeded};
            var calls=new List<LlmToolCall>{call};
            int count=variant=="many"?65:policy.ContinuationRecentToolOutputsKeptVerbatim+2;
            for(int k=1;k<count;k++)calls.Add(new(){Id="read"+k,Name="map_hex",ArgumentsJson="{\"x\":1,\"y\":2}"});
            var history=Session.SanitizeToolCallsForHistory(calls);
            var assistant=new LlmChatMessage{Role="assistant",ToolCalls=history};
            var answer=new LlmChatMessage{Role="tool",ToolCallId=call.Id,Name=call.Name,Content=text};
            if(variant=="errorCode")line.ErrorCode="InvalidSelector";
            if(variant=="wrongSeat")line.EmpireIndex=2;
            if(variant=="wrongTurn")line.Turn=27;
            if(variant=="wrongRound")line.Round=4;
            if(variant=="sequence")line.ProviderCallSequence=6;
            if(variant=="hasOrder")line.OrderRows=1;
            if(variant=="orderReceipt")line.ReceiptId="foreign";
            if(variant=="pending")line.PendingVerification=true;
            if(variant=="wrongId")line.ToolCallId="old";
            if(variant=="wrongMoment")v.Meta.SeatObservationSequence=94;
            if(variant=="foreignClock")v.Meta.EmpireIndex=2;
            if(variant=="clock")line.Delivery=receipt with{ReturnedCapturedAtUtc=v.Meta.CapturedAtUtc.AddTicks(1)};
            if(variant=="frame")line.Delivery=receipt with{ReturnedFrame=33};
            if(variant=="wrongDigest")line.Delivery=receipt with{BodySha256=new string('A',64)};
            if(variant=="different")outcome=outcome with{UpdatedView=TacticalView(1)};
            var batch=new ToolDeliveryProof.FirstPanelFailure.Batch(history);
            if(variant!="missing")batch.Capture(1,28,3,7,0,call,outcome,v,line,text);
            string serialized=JsonSerializer.Serialize(answer);
            answer=new(){Role="tool",ToolCallId=call.Id,Name=call.Name,Content=text,FirstError=batch.Find(call.Id)};
            Assert(JsonSerializer.Serialize(answer)==serialized,"host-only marker changed the serialized shape");
            var messages=new List<LlmChatMessage>{new(){Role="system",Content="s"},new(){Role="user",Content="u"}};
            int n=policy.IsHighCapacity?60:32;
            for(int k=0;k<n;k++){
                string id="older"+k;
                messages.Add(new(){Role="assistant",ToolCalls=[new(){Id=id,Name="move_army",ArgumentsJson="{}"}]});
                messages.Add(new(){Role="tool",ToolCallId=id,Name="move_army",Content=""});
            }
            messages.Add(assistant);int start=messages.Count;messages.Add(answer);
            for(int k=1;k<count;k++)
                messages.Add(new(){Role="tool",ToolCallId=calls[k].Id,Name=calls[k].Name,Content="ok"});
            if(variant=="other")
                messages[start+1].Content=new string('x',policy.ContinuationMinCompactableReadOnlyChars+80);
            if(variant is "budget" or "over")
                messages[^1].Content=new string('a',24000+(variant=="over"?1:0)-text.Length-2*(count-2));
            if(variant=="wire")messages[start]=answer=JsonSerializer.Deserialize<LlmChatMessage>(JsonSerializer.Serialize(answer))!;
            if(variant=="newCall")assistant.ToolCalls=Session.SanitizeToolCallsForHistory(calls);
            if(variant=="tamper")answer.Content=text+"!";
            if(variant=="wrongArgs")history[0].ArgumentsJson="{}";
            if(variant=="lateDuplicate")messages[^1].ToolCallId=history[^1].Id=history[1].Id;
            if(variant=="slot")
            {
                (history[0],history[1])=(history[1],history[0]);
                (messages[start],messages[start+1])=(messages[start+1],messages[start]);
            }
            if(variant=="older")
            {
                messages.Add(new(){Role="assistant",ToolCalls=[new(){Id="new",Name="map_hex"}]});
                messages.Add(new(){Role="tool",Name="map_hex",ToolCallId="new",Content="ok"});
            }
            int goal=variant switch {
                "hard"=>policy.ContinuationHardBudgetChars+1,"hardEdge"=>policy.ContinuationHardBudgetChars,
                "below"=>policy.ContinuationTriggerChars,_=>policy.ContinuationTriggerChars+1};
            int extra=goal-Compactor.MeasureContinuationChars(messages);
            for(int k=0;k<n;k++) messages[3+2*k].Content=new string('z',extra/n+(k<extra%n?1:0));
            string issued=answer.Content!;
            string prior=JsonSerializer.Serialize(assistant);
            for(int attempt=0;attempt<2;attempt++)
            {
                var metrics=Compactor.ApplyToolOutputsOnly(messages,policy.ContinuationTriggerChars,
                    policy.ContinuationReadOnlyTargetChars,policy.ContinuationHardBudgetChars,
                    policy.ContinuationRecentToolOutputsKeptVerbatim,policy.ContinuationMinCompactableReadOnlyChars);
                Assert((attempt!=0 || metrics.RawChars==goal) && JsonSerializer.Serialize(assistant)==prior &&
                    messages.Skip(start).Contains(answer) && answer.ToolCallId=="panel","pairing or budget changed "+variant);
                Assert(keep?answer.Content==issued:answer.Content!.Length<=Compactor.MaxReadOnlyStubChars &&
                    !answer.Content.Contains("UnknownPropertyName"),"unexpected first delivery "+variant+" "+policy.IsHighCapacity);
                if(variant=="other")Assert(messages[start+1].Content!.Length<=Compactor.MaxReadOnlyStubChars,
                    "one error protected an unrelated sibling");
            }
        }
        foreach(var policy in new[]{PromptBudgetPolicy.Legacy80K,PromptBudgetPolicy.HighCapacity1M70})
        {
            string tag=policy.IsHighCapacity?"large":"legacy";
            run("SR37 panel errors 272 "+tag+" genuine formatted error and exact limits",()=>
            {
                Check(policy,"unextended",policy.IsHighCapacity||patched);
                Check(policy,"below",true);
                foreach(var kind in new[]{"soft","budget","hardEdge","other"})Check(policy,kind,patched);
                foreach(var kind in new[]{"over","hard","many","older","lateDuplicate"})Check(policy,kind,false);
            });
            run("SR37 panel errors 272 "+tag+" no protection from copied labels or old observations",()=>
            {
                foreach(var kind in new[]{"quoted","double","falsePage","wire","newCall","tamper","wrongArgs","slot",
                    "success","missing","different","errorCode","wrongSeat","wrongTurn","clock","sequence","pending",
                    "hasOrder","wrongId","wrongMoment","foreignClock","wrongDigest","frame","orderReceipt","wrongRound"})
                    Check(policy,kind,false);
            });
        }
    }
}
