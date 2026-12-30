using System.Globalization;
using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Budget=HumankindArena.Orchestrator.Llm.ToolOutputContinuationCompactor;
using Session=HumankindArena.Orchestrator.EmpireTurnToolSession;
using Sim=HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed record MovedSlot280(LlmToolCall Call,EmpireCompleteHumanView Before,ToolProcessOutcome Outcome,ToolCallAuditLine Row)
    {
        internal string Body=>Outcome.Feedback.TrimEnd();
        internal ToolDeliveryProof Proof=>Row.Delivery!;
    }

    // Synthetic DTOs and the ordinary local serializer only. No provider, recorder or game is started.
    private static void RunMoveWire280(Action<string,Action> run)
    {
        // Same synthetic signed body in the host and TransferAudit controls. No file hand-off.
        const string prefix="Army `44` now at `(2,1)` in Terr#3 (MP=`1.0/4.0` (`25%`) [Observed MP 2 -> 1. "+
            "Base terrain costs alone may differ from the actual path. Check map_route before movement.], "+
            "MultiTurnGoTo=`(8,1)`, NewlyRevealedHexes=`+0`, LiveCuriosityPins=`0`) "+
            "Destination (8,1) remains active. Arrival is unconfirmed. ";
        const string end="\nOwn order 44 | F20 (1,1) MP 2/4, no prior target | F25 (2,1) MP 1/4 | "+
            "selected (8,1) active. Arrival unconfirmed. Continue action unavailable now.";
        const string lead=prefix+"Check military for progress without resending.";
        const string sent="SUCCESS: "+lead+end;
        const string previous="SUCCESS: "+prefix+"Read your army again before issuing another order."+end;
        const string tick="\n\n[T61 E1 turn response 10/80] 71 response(s) left including this one.";
        const string warning=" The previous request used at least 70% of the local input estimate limit. "+
            "Earlier reasoning and tool history count toward this limit. Prioritize outstanding decisions, "+
            "keep follow-ups focused, and use end_turn when ready. A long session can pause before you use every response.";

        static EmpireCompleteHumanView Page(int frame,bool oldFog=false)
        {
            var v=FieldView(1);
            var m=v.Meta;m.BridgeVersion="0.6.20";m.GameId="g";m.LoadId="l";m.EmpireGuid=111;
            m.IsAlive=true;m.WorldSeed=null;m.Turn=61;m.WorldWidth=10;m.WorldHeight=6;m.WorldWrap=true;
            m.SandboxFrame=frame;m.SeatObservationSequence=frame;m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame);
            v.UnavailableSections=[];v.Map.HexTilesIncluded=true;v.Map.ExploredHexTiles=[];v.Map.VisibleCollectibles=[];
            v.Map.TotalWorldTiles=60;v.Map.ExploredTileCount=60;v.Map.VisibleTileCount=oldFog?59:60;
            static ArmyCompleteState Own(ulong id,int tile,int? dest,decimal ratio)=>new(){
                ArmyGuid=id,OwnerEmpireIndex=1,TileIndex=tile,Column=tile%10,Row=tile/10,TerritoryIndex=3,
                MovementSpeed=4,State="Idle",IsAutoExplore=false,IsLocked=false,IsRetreating=false,
                GoToDestinationTileIndex=dest,GoToDestinationTurn=dest.HasValue?1:null,
                OwnCondition=new(){OwnRosterVerified=true,HasGoToAction=dest.HasValue,CanFurtherGoToAction=false,
                    IsLockedByBattle=false},UnitsTotalCount=1,
                Units=[new(){UnitGuid=id+1,DefinitionName="Scout",MovementRatioExact=ratio,MovementRatio=(float)ratio}]};
            var left=frame<25?Own(44,11,null,.5m):frame<31?Own(44,12,18,.25m):Own(44,13,14,0);
            var right=frame<28?Own(54,21,null,1):Own(54,22,23,0);
            v.Military.VisibleForeignArmies=[];v.Military.OwnSquadrons=[];
            v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=2;v.Military.OwnArmies=[left,right];
            for(int n=0;n<60;n++)v.Map.ExploredHexTiles.Add(new(){TileIndex=n,Column=n%10,Row=n/10,
                VisibilityState=oldFog && n==12?"ExploredFogged":"LiveVisible",TerritoryIndex=3,
                VisibleArmyGuid=n==left.TileIndex?44UL:n==right.TileIndex?54UL:0UL});
            return v;
        }
        static LlmToolCall Call(string name,string id,ulong who,int to)=>new(){Name=name,Id=id,
            ArgumentsJson=JsonSerializer.Serialize(new{armyId=who.ToString(CultureInfo.InvariantCulture),x=to%10,y=to/10,maxTurns=2})};

        static MovedSlot280 Capture(EmpireCompleteHumanView a,LlmToolCall call,ToolProcessOutcome answer)
        {
            string body=Session.FramePlayerPanel(call,a,answer.Feedback);
            var b=answer.UpdatedView;
            var proof=ToolDeliveryProof.Capture(body,1,61,a,b,call.Name,call.ArgumentsJson,answer.Route,answer.Range,
                answer.March,call.Id)!.WithAlertPage(call.Name,answer,a,1,61,body)
                .WithMovementAlert(call,answer,a,1,61,body).WithRouteAlert(call,answer,a,1,61,body)
                .WithSeaForecast(answer.SeaForecast,b,body).WithFramedOrder(call,answer,a,1,61,body)
                .WithPanelAlert(call,answer,a,1,61,body);
            int n=answer.AuditedActions.Count;
            var row=new ToolCallAuditLine{Turn=61,EmpireIndex=1,ProviderCallSequence=41,Round=9,Delivery=proof,
                ToolName=call.Name,ToolCallId=call.Id,ArgumentsJson=call.ArgumentsJson,Succeeded=answer.Succeeded,
                TargetKey=answer.TargetKey,PendingVerification=false,IsEndTurnGate=false,OrderRows=n,
                ReceiptId=n==0?null:b.Meta.SandboxFrame.ToString("X32",CultureInfo.InvariantCulture),
                VerifiedActions=OrderAudit.VerifiedActions(answer.AuditedActions.Select(x=>x.Res)),
                Observation=PlayerOrderObservation.Capture(1,61,a,answer)};
            Assert(body==answer.Feedback && proof.HasFullBody(body) && row.VerifiedActions==n,"Wire280 unexpected envelope.");
            return new(call,a,answer,row);
        }

        static MovedSlot280 Move(EmpireCompleteHumanView a,EmpireCompleteHumanView b,string id,ulong actor,int target,
            bool alert=false)
        {
            var tc=Call("move_army",id,actor,target);
            var cmd=new GameActionCommandDto{ActionType=tc.Name,ActionId=id,Parameters=new(){
                ["armyGuid"]=actor.ToString(CultureInfo.InvariantCulture),["tileIndex"]=target.ToString(CultureInfo.InvariantCulture),
                ["maxTurns"]="2"}};
            var r=new GameActionResultDto{ActionType=tc.Name,ActionId=id,OrderType="OrderGoTo",Succeeded=true,
                OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,PathResultStatus="Success",
                OutcomeKind=OrderOutcomeKind.Applied};
            var positions=Sim.MarchWindow.Open(a,cmd,r)!;
            positions.Add(b);
            var result=Sim.VerifySimulationStateDiffOutcome(1,cmd,r,a,b);
            Assert(result.Outcome==OrderOutcomeKind.Applied,"Wire280 missing movement setup.");
            var (march,shown)=positions.DescribeArrival(result.Feedback,b,cmd,r,tc);
            var pair=typeof(Sim).GetMethod("WithMovePair",System.Reflection.BindingFlags.NonPublic|
                System.Reflection.BindingFlags.Static)??throw new InvalidOperationException("Missing pair renderer.");
            var vm=(string)pair.Invoke(null,new object[]{Sim.WithMarchDetails(shown,march,""),cmd,r,a,b})!;
            r.VerificationMessage=vm;
            var outcome=new ToolProcessOutcome(true,"SUCCESS: "+vm,[(cmd,r)],b,TargetKey:cmd.Parameters["armyGuid"]){March=march};
            if(alert)outcome=outcome.PrependReadAlert("- Current observation").AppendTurnAlert("- Public changes this turn");
            return Capture(a,tc,outcome);
        }

        static MovedSlot280 Preview(EmpireCompleteHumanView v)
        {
            var army=v.Military.OwnArmies.Single(x=>x.ArmyGuid==44);
            var call=Call("map_route","preview",44,18);
            var q=new RoutePreviewRequestDto{ExpectedOriginTileIndex=12,TargetTileIndex=18,ArmyGuid=44,
                ExpectedTurn=61,LoadId="l",Options=new(){MaxTurns=2}};
            var reply=new RoutePreviewResponseDto{ViewerEmpireIndex=1,Turn=61,LoadId="l",OriginTileIndex=12,
                TargetTileIndex=18,ArmyGuid=44,EffectiveOptions=new(){MaxTurns=2},Succeeded=true,TotalSteps=6,
                RequestStatus="Completed",PathResultStatus="Success",AStarResultStatus="Success",TurnsRequired=2,
                StepTileIndices=[13,14,15,16,17,18],Steps=[]};
            for(int i=0;i<6;i++)reply.Steps.Add(new(){IsExplored=true,TileIndex=13+i,Column=i+3,Row=1,StepIndex=i,
                TurnIndex=i<2?1:2,TransitionFlags="None",TransitionCost=.5m,TransitionCostRaw=500});
            string args=call.ArgumentsJson;
            var shown=LiveMapDatabase.FormatRoutePreview(v,army,8,1,reply);
            shown=RouteReading.RangeHint(v,q,reply,args,shown);
            var route=RouteReading.Capture(v,q,reply,args)!;
            var label=route.ActiveDestination(v,q,args,shown);
            Assert(label!=shown && label.Contains("At input F25 army 44 had GoTo active for (8,1).") &&
                label.Contains("Do not repeat move_army") && route.ActiveDestination(Page(31),q,args,shown)==shown,
                "Wire280 a later order changed a read-only preview.");
            string text=InspectionAndMetaToolHandler.SanitizeWithWarning(SelectedApproachAdvice.Preview(v,route,args,label));
            return Capture(v,call,new ToolProcessOutcome(true,text,[],v,TargetKey:"44->(8,1)"){Route=route});
        }

        var xs=new LlmEndpointProfile{ProviderName="XS",Model="deepseek-v4.1-flash-1214",ReasoningEffort="max",
            MaxOutputTokens=393216,RequireServedModelMatch=true,Stream=false,ParallelToolCalls=true};
        var policy=PromptBudgetPolicy.FromExplicitEffectiveInputTokens(570784);
        var limits=new Session.SessionBudgetResolution(policy,393216,570784,"EqualBudgetResearch");
        object[] tools=new[]{"move_army","map_route","map_city","view_panel","army_upkeep"}.Select(name=>
            TurnToolCatalog.AllSpecs[name].OpenAiDefinition).ToArray();
        (string Json,int ToolSchemaChars) Wire(List<LlmChatMessage> rows)=>
            OpenAiStreamingClient.BuildChatCompletionsPayload(xs,rows,false,tools,"auto",true);
        static List<LlmChatMessage> Start(int width=0)
        {
            List<LlmChatMessage> rows=[new(){Role="system",Content="S"},new(){Role="user",Content="U"}];
            var v=Page(20);
            for(int i=0;i<8;i++){
                int count=width==0?1:i==7?4:5;
                var prior=Enumerable.Range(0,count).Select(j=>new LlmToolCall{Name="map_city",Id=$"earlier_{i}_{j}",
                    ArgumentsJson="""{"cityId":"123"}"""}).ToList();
                rows.Add(new(){Role="assistant",ToolCalls=Session.SanitizeToolCallsForHistory(prior)});
                foreach(var p in prior)rows.Add(new(){Role="tool",ToolCallId=p.Id,Name=p.Name,
                    Content="Overview\n"+new string('城',width)});
                Session.ReportRemainingResponses(rows,v,1,61,i+2,80,false,true);
            }
            return rows;
        }
        bool Matches(List<LlmChatMessage> rows,string payload)=>OpenAiStreamingClient.ComputeWireMatches(xs,rows,tools,
            "auto",new(){RequestPayloadJson=payload,RequestedModel=xs.Model,ServedModel=xs.Model,
            ReasoningEffort=xs.ReasoningEffort,StreamRequested=false,ParallelToolCallsWireSent=true,MaxOutputTokens=xs.MaxOutputTokens});
        static void Batch(List<LlmChatMessage> rows,params MovedSlot280[] slots)
        {
            var calls=slots.Select(x=>x.Call).ToList();
            Assert(Session.HasCompleteCallEnvelope(new(){Succeeded=true,FinishReason="tool_calls",ToolCalls=calls}),
                "Wire280 malformed synthetic origin.");
            rows.Add(new(){Role="assistant",Content=null,ReasoningContent="",ToolCalls=Session.SanitizeToolCallsForHistory(calls)});
            foreach(var s in slots)rows.Add(new(){Role="tool",ToolCallId=s.Call.Id,Name=s.Call.Name,Content=s.Body});
        }

        // HasFullBody binds a prefix only. For these cases also require a single typed
        // echo block in its original order and a separately declared, exact last suffix.
        static bool Intact(string json,MovedSlot280[] slots,string suffix)
        {
            using var input=JsonDocument.Parse(json);
            var m=input.RootElement.GetProperty("messages");
            int n=m.GetArrayLength()-slots.Length-1;
            if(n<2 || m[n].GetProperty("role").GetString()!="assistant")return false;
            var calls=m[n].GetProperty("tool_calls");
            if(calls.GetArrayLength()!=slots.Length || slots.Select(z=>z.Call.Id).Distinct().Count()!=slots.Length)return false;
            for(int j=0;j<slots.Length;j++){
                var x=slots[j];var c=calls[j];var f=c.GetProperty("function");var response=m[n+j+1];
                string body=response.GetProperty("content").GetString()!;
                if(c.GetProperty("index").GetInt32()!=j || c.GetProperty("type").GetString()!="function" ||
                    c.GetProperty("id").GetString()!=x.Call.Id || f.GetProperty("name").GetString()!=x.Call.Name ||
                    f.GetProperty("arguments").GetString()!=x.Call.ArgumentsJson ||
                    response.GetProperty("role").GetString()!="tool" || response.GetProperty("tool_call_id").GetString()!=x.Call.Id ||
                    x.Proof.BodyChars!=x.Body.Length || !x.Proof.HasFullBody(body) ||
                    body!=x.Body+(j==slots.Length-1?suffix:""))return false;
            }
            return true;
        }

        static RequestBudgetCheck Previous(long estimate)=>
            new RequestBudgetCheck("EqualBudgetResearch",570784,393216,1000000,(int)(estimate*5/2),null,estimate,null)
                .WithReportedUsage(350000,true,false);
        static void Clock(List<LlmChatMessage> rows,EmpireCompleteHumanView v,RequestBudgetCheck? prior)
        {
            Session.ReportRemainingResponses(rows,v,1,61,10,80,false,true,prior);
            Session.InjectRoundCapNoticeIfNeeded(rows,10,80,false);
        }
        static MovedSlot280[] Mixed()
        {
            var a=Page(20);var b=Page(25);var c=Page(28);var d=Page(31);
            return [Move(a,b,"one",44,18),Preview(b),Move(b,c,"two",54,22),Move(c,d,"replace",44,14)];
        }
        static string Replay(MovedSlot280[] slots,EmpireCompleteHumanView next)
        {
            var history=new PreviousMoveHistory();
            foreach(var x in slots)history.Observe(x.Row,x.Before,x.Outcome,true);
            string text=history.Opening(next,1,62);
            Assert(history.Opening(next,1,62)=="","Wire280 repeated a previous-turn notice.");
            return text;
        }

        static EmpireCompleteHumanView Ended285(int at=13)
        {
            var v=Page(35);v.Meta.Turn=62;
            var a=v.Military.OwnArmies[0];
            v.Map.ExploredHexTiles[a.TileIndex].VisibleArmyGuid=0;
            a.TileIndex=at;a.Column=at%10;a.Row=at/10;
            v.Map.ExploredHexTiles[at].VisibleArmyGuid=a.ArmyGuid;
            a.OwnCondition!.HasGoToAction=false;a.OwnCondition.CanFurtherGoToAction=false;
            a.GoToDestinationTileIndex=a.GoToDestinationTurn=null;
            return v;
        }
        const string prior285="F25 (2,1). Off target (8,1). GoTo off. Cause unknown.";
        const string old285="Away from the selected tile. GoTo inactive. Cause unknown.";
        run("R285 stopped route: exact returned position and goal fit the previous opening line",()=>{
            var slot=Move(Page(20),Page(25),"first",44,18);
            var opening=Ended285();
            const string expected="\n[Own moves T61, checked at T62 E1 F35]\nArmy 44 at (3,1). "+
                prior285+"\nDo not repeat move_army to check progress.\n";
            var suffix=Replay([slot],opening);
            Assert(suffix==expected && prior285.Length<=old285.Length && slot.Proof.HasFullBody(slot.Body) &&
                slot.Body.Contains("Arrival is unconfirmed.") && slot.Proof.March is {Target:18,Positions.Length:2},
                "history or original signed movement changed");
            string hud=Batch2Prompt(opening);
            List<LlmChatMessage> rows=[new(){Role="system",Content="S"},new(){Role="user",Content=hud+suffix}];
            string json=Wire(rows).Json;
            using var doc=JsonDocument.Parse(json);
            Assert(Matches(rows,json) && doc.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()==hud+expected &&
                RequestBudgetCheck.Measure(limits,1000000,xs,json) is {PreflightViolation:null},
                "wire omitted the later observation");
            Assert(Replay([slot],Ended285(12)).Contains("Army 44 at (2,1). "+prior285) &&
                Replay([slot],Ended285(18)).Contains("At the selected tile. GoTo inactive."),
                "same observed position or actual target read incorrectly");
            foreach(bool eligible in new[]{true,false}){
                var next=Ended285();var own=next.Military.OwnArmies[0];
                own.GoToDestinationTileIndex=18;own.GoToDestinationTurn=0;
                own.OwnCondition!.HasGoToAction=true;own.OwnCondition.CanFurtherGoToAction=eligible;
                string shown=Replay([slot],next);
                Assert(!shown.Contains(prior285) && shown.Contains("CanFurtherGoToAction="+(eligible?"true.":"false.")),
                    "eligibility became proof of movement");
            }
        });
        run("R285 stopped route: prior and current vision, clocks and unique identities",()=>{
            var slot=Move(Page(20),Page(25),"first",44,18);
            foreach(var tile in new[]{12,18})foreach(string fog in new[]{"Detected","ExploredFogged"}){
                var next=Ended285();
                next.Map.ExploredHexTiles[tile].VisibilityState=fog;
                Assert(Replay([slot],next).Contains(old285),"observations reused under fog");
            }
            foreach(bool prior in new[]{true,false}){
                var a=Page(20);var b=Page(25);
                (prior?a:b).Map.ExploredHexTiles[18].VisibilityState="ExploredFogged";
                var hidden=Move(a,b,"fog",44,18);
                Assert(Replay([hidden],Ended285()).Contains(old285),"opening revealed an unobserved prior goal");
            }
            var duplicate=Ended285();
            duplicate.Map.ExploredHexTiles.Add(new(){TileIndex=60,Column=8,Row=1,VisibilityState="LiveVisible"});
            Assert(Replay([slot],duplicate).Contains(old285),"coordinate alias");
            foreach(Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.LoadId="other",v=>v.Meta.Turn=63,v=>v.Meta.EmpireIndex=2,v=>v.Meta.EmpireGuid=777,
                v=>v.Meta.SeatObservationSequence=25,v=>v.Meta.SandboxFrame=25,
                v=>v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(25),
                v=>v.Military.OwnArmies[0].Units[0].UnitGuid=81,v=>v.Military.OwnArmies[0].IsLocked=true,
                v=>v.Military.OwnArmies[0].OwnCondition!.CanFurtherGoToAction=true,
                v=>v.Military.OwnArmies[0].GoToDestinationTileIndex=18,
                v=>v.Map.ExploredHexTiles[13].VisibleArmyGuid=0}){
                var next=Ended285();change(next);
                Assert(Replay([slot],next)=="","unbound actor or opening");
            }
            var weak=Move(Page(20),Page(25),"weak",44,18);
            weak.Row.Observation=null;
            Assert(Replay([weak],Ended285())=="","missing observation");
            var log=new PreviousMoveHistory();
            log.Observe(slot.Row,null,slot.Outcome,true);
            Assert(log.Opening(Ended285(),1,62)=="","no player input");
        });
        run("R285 stopped route: intervention, retained target and no extra budget",()=>{
            var a=Page(20);var b=Page(25);var x=Move(a,b,"first",44,18);
            var y=Move(b,Page(28),"other",54,23);
            Assert(Replay([x,Preview(b)],Ended285()).Contains(prior285) &&
                Replay([x,y],Ended285()).Contains(old285),"later order and read-only tool conflated");
            string replace=Replay(Mixed(),Ended285(15));
            Assert(replace.Contains("F31 (3,1). Off target (4,1). GoTo off.") &&
                !replace.Contains("Off target (8,1)"),"stale pre-redirect goal");
            var later=Move(Page(28),Page(31),"reassign",44,14);
            later.Row.PendingVerification=true;
            Assert(Replay([x,later],Ended285())=="","unverified intervening command");
            var mirror=new GameActionCommandDto{ActionId="memo",ActionType="update_strategic_scratchpad",Parameters=[]};
            var answer=new GameActionResultDto{ActionId="memo",ActionType=mirror.ActionType,
                Succeeded=true,OrderType="EmpireMemoryScratchpad",OrderResponse="NotGameOrder"};
            string AfterNote(bool valid){
                var m=new PreviousMoveHistory();
                m.Observe(x.Row,a,x.Outcome,true);
                m.Observe(new(){ToolName="save_notes",ToolCallId="memo",Turn=61,EmpireIndex=1,
                    Succeeded=valid,PendingVerification=!valid},b,
                    new(true,"synthetic",[(mirror,answer)],b),true);
                return m.Opening(Ended285(),1,62);
            }
            Assert(AfterNote(true).Contains(prior285) && AfterNote(false).Contains(old285),"note changed the frame");
            var many=Page(25);many.Meta.SandboxFrame=1000000000;
            var edge=Move(a,many,"large",44,18);
            var future=Ended285();future.Meta.SandboxFrame=1000000001;
            Assert(Replay([edge],future).Contains(old285),"longer than the former reading");
        });

        run("R280 wire: actual typed movement response through the 70 percent boundary with no March",()=>
        {
            var a=Page(20,true);var b=Page(25);
            var x=Move(a,b,"one",44,18);
            Assert(x.Body==sent && x.Proof.March==null && x.Proof.MovePairVersion==1 &&
                x.Proof.InputObservation==20 && x.Proof.ReturnedObservation==25 && !x.Proof.HasFullBody(previous) &&
                xs.PreserveToolHistory() && Session.HasDecisionFrame(b),"Wire280 different body or ineligible identity.");
            foreach(long estimate in new[]{399548L,399549L}){
                var rows=Start();Batch(rows,x);
                var metrics=Budget.ApplyToolOutputsOnly(rows,policy.ContinuationTriggerChars,policy.ContinuationReadOnlyTargetChars,
                    policy.ContinuationHardBudgetChars,policy.ContinuationRecentToolOutputsKeptVerbatim,
                    policy.ContinuationMinCompactableReadOnlyChars);
                var prior=Previous(estimate);
                string tail=tick+(estimate==399549?warning:"");
                Clock(rows,b,prior);Clock(rows,b,prior);
                var request=Wire(rows);
                var check=RequestBudgetCheck.Measure(limits,1000000,xs,request.Json)!;
                Assert(tail.Length==(estimate==399549?348:70) && Intact(request.Json,[x],tail) && Matches(rows,request.Json) &&
                    check.PreflightViolation==null && check.CandidateUtf8Bytes==Encoding.UTF8.GetByteCount(request.Json) &&
                    Budget.MeasureContinuationChars(rows)==metrics.Chars+tail.Length &&
                    x.Proof.HasFullBody(sent+"\nadditional") && !x.Proof.HasFullBody(sent+"x"),
                    "Wire280 clock charge or signed prefix changed.");
                rows[^1].Content=sent+tail+"\nadditional";
                Assert(!Intact(Wire(rows).Json,[x],tail) && !Matches(rows,request.Json),"Unknown whitespace suffix treated as exact.");
                rows[^1].Content=previous+tail;
                Assert(!Intact(Wire(rows).Json,[x],tail),"An older receipt was repaired by its clock.");
            }
            var next=Page(35);next.Meta.Turn=62;next.Military.OwnArmies[0].GoToDestinationTileIndex=18;
            Assert(Replay([x],next)=="","Wire280 no sampled displacement became a new-turn special reminder.");
        });

        run("R280 wire: two armies, read-only route, active flag at the selected tile and later redirect",()=>
        {
            var slots=Mixed();var left=slots[0];var read=slots[1];var right=slots[2];var last=slots[3];
            Assert(left.Proof.March is {Army:44,Target:18} && left.Body.Contains(lead) &&
                read.Proof.Route is {Army:44,Destination:18,Frame:25} && read.Proof.March==null &&
                read.Row.Observation==null && read.Row.VerifiedActions==0 && read.Row.OrderRows==0 &&
                right.Body.Contains("Army `54` now at `(2,2)`") && right.Body.Contains("GoTo(active)=`(3,2)`") &&
                !right.Body.Contains("No active route") && !right.Body.Contains("Own order ") &&
                last.Proof.March is {Army:44,Target:14} && last.Body.Contains("prior target (8,1)") &&
                last.Body.Contains("selected (4,1) active.") && !last.Body.Contains("without resending") &&
                slots.Select(x=>x.Proof.InputFrame).SequenceEqual(new int?[]{20,25,25,28}) &&
                slots.Select(x=>x.Proof.ReturnedFrame).SequenceEqual(new int?[]{25,25,28,31}),
                "Wire280 lost the displayed frame or certified route completion.");
            Assert(!Session.HasCompleteCallEnvelope(new(){Succeeded=true,FinishReason="tool_calls",
                ToolCalls=[left.Call,new(){Id=left.Call.Id,Name=last.Call.Name,ArgumentsJson=last.Call.ArgumentsJson}]}),
                "Wire280 duplicate id accepted for two different goals.");
            var rows=Start();Batch(rows,slots);
            var add=Session.FormatNewlyMountedToolsNotice(new(){ActiveToolNames=["move_army","map_route"]},
                new(){ActiveToolNames=["move_army","map_route","army_upkeep"]},last.Outcome.UpdatedView);
            Assert(!string.IsNullOrEmpty(add),"Wire280 missing synthetic palette change.");
            rows[^1].Content=(rows[^1].Content??"").TrimEnd()+"\n"+add;
            Clock(rows,last.Outcome.UpdatedView,Previous(399549));
            string tail="\n"+add+tick+warning;
            Assert(Intact(Wire(rows).Json,slots,tail),"Wire280 menu text was folded into the wrong tool.");
            (rows[^4],rows[^2])=(rows[^2],rows[^4]);
            Assert(!Intact(Wire(rows).Json,slots,tail),"Wire280 slot permutation passed.");
            (rows[^4],rows[^2])=(rows[^2],rows[^4]);
            rows[^5].ToolCalls![0].ArgumentsJson=last.Call.ArgumentsJson;
            Assert(!Intact(Wire(rows).Json,slots,tail),"Wire280 wrong target in assistant echo passed.");
            rows[^5].ToolCalls![0].ArgumentsJson=left.Call.ArgumentsJson;
            rows[^4].Content=last.Body;
            Assert(!Intact(Wire(rows).Json,slots,tail),"Wire280 wrong order result passed.");
            var next=Page(35);next.Meta.Turn=62;
            string shown=Replay(slots,next);
            Assert(shown.Contains("Army 44 at (3,1). GoTo active for the same destination.") &&
                !shown.Contains("Army 54") && !shown.Contains("At the selected tile."),"Wire280 lost replacement or inferred completion.");
            next.Military.OwnArmies[0].GoToDestinationTileIndex=18;
            Assert(Replay(slots,next)=="","Wire280 prior goal survived the replacement.");
            next.Military.OwnArmies[0].GoToDestinationTileIndex=14;next.Meta.LoadId="new";
            Assert(Replay(slots,next)=="","Wire280 carried a receipt across loads.");
        });

        const string atGoal281=" [On listed tile. GoTo active. This army cannot use continue_routes now. Route completion unconfirmed. Check military without resending.]";
        static EmpireCompleteHumanView Opening281()
        {
            var v=Page(35);v.Meta.Turn=62;
            var left=v.Military.OwnArmies[0];var right=v.Military.OwnArmies[1];
            left.GoToDestinationTileIndex=18;left.OwnCondition.CanFurtherGoToAction=true;
            left.Units[0].MovementRatioExact=1m;left.Units[0].MovementRatio=1f;
            right.TileIndex=23;right.Column=3;right.GoToDestinationTurn=0;
            right.Units[0].MovementRatioExact=0.5m;right.Units[0].MovementRatio=0.5f;
            v.Map.ExploredHexTiles[22].VisibleArmyGuid=0;v.Map.ExploredHexTiles[23].VisibleArmyGuid=54;
            return v;
        }
        run("R281 two independent tickets, one current on-goal reading and one continuing army",()=>
        {
            var a=Page(20);var b=Page(25);var c=Page(28);
            MovedSlot280[] pair=[Move(a,b,"a44",44,18),Move(b,c,"b54",54,23)];
            var receipt=Start();Batch(receipt,pair);Clock(receipt,c,Previous(399548));
            Assert(pair[0].Proof.March is {Army:44,Target:18} && pair[1].Proof.March is {Army:54,Target:23} &&
                pair.All(x=>x.Body.Contains("Arrival is unconfirmed.")) && pair[0].Row.ReceiptId!=pair[1].Row.ReceiptId &&
                Intact(Wire(receipt).Json,pair,tick),"Two distinct original movements were not kept intact.");
            var v=Opening281();var army=v.Military.OwnArmies[1];
            const string h="\n[Own moves T61, checked at T62 E1 F35]\n";
            const string l="Army 44 at (3,1). GoTo active for the same destination. CanFurtherGoToAction=true.\n";
            const string r="Army 54 at (2,2). GoTo active for the same destination. CanFurtherGoToAction=true.\n";
            const string z="Do not repeat move_army to check progress. Check the military panel for the full continue_routes group.\n";
            string suffix=Replay(pair,v);
            Assert(suffix==h+l+z && !TurnStartMovementSettler.IsArmyPendingAutoMove(army) &&
                HumankindArena.PlayerScope.ArmyReadinessOptions.Continuing(v) is [{ArmyGuid:44}] &&
                EnginePanelInspector.ArmyPathTime(v,army)=="" && EnginePanelInspector.ListedRouteNote(v,army)=="",
                "A pending flag became a completed move or a second continuation option.");
            string hud=Batch2Prompt(v);
            string held=Batch2LineContaining(hud,"Own Army `armyId=\"54\"`");
            Assert(hud.Split(atGoal281).Length==2 && held.Contains("GoTo=`(3,2)`") && held.Contains(atGoal281) &&
                !Batch2LineContaining(hud,"Own Army `armyId=\"44\"`").Contains(atGoal281) &&
                hud.Contains("active GoTo (army→target) 44→(8,1)."),"The qualified row displaced another army or its guide.");
            List<LlmChatMessage> opening=[new(){Role="system",Content="S"},new(){Role="user",Content=hud+suffix}];
            string json=Wire(opening).Json;
            using var doc=JsonDocument.Parse(json);
            string sentUser=doc.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!;
            Assert(Matches(opening,json) && sentUser==hud+suffix && sentUser[hud.Length..]==h+l+z &&
                RequestBudgetCheck.Measure(limits,1000000,xs,json) is {PreflightViolation:null},"Opening wire or suffix changed.");
            var both=Opening281();var second=both.Military.OwnArmies[1];second.TileIndex=22;second.Column=2;
            both.Map.ExploredHexTiles[22].VisibleArmyGuid=54;both.Map.ExploredHexTiles[23].VisibleArmyGuid=0;
            second.OwnCondition.CanFurtherGoToAction=true;second.GoToDestinationTurn=1;
            Assert(Replay(pair,both)==h+l+r+z && !Batch2Prompt(both).Contains(atGoal281),
                "Both active off-goal rows used to have an exact history suffix.");
            var shared=Opening281();shared.Military.OwnArmies[0].GoToDestinationTileIndex=23;
            var same=Batch2Prompt(shared);
            Assert(Replay(pair,shared)=="" && same.Split(atGoal281).Length==2 &&
                Batch2LineContaining(same,"Own Army `armyId=\"54\"`").Contains(atGoal281) &&
                !Batch2LineContaining(same,"Own Army `armyId=\"44\"`").Contains(atGoal281),
                "A shared destination or another army's changed goal inherited an old completion.");
            army.OwnCondition.HasGoToAction=false;army.GoToDestinationTileIndex=army.GoToDestinationTurn=null;
            Assert(Replay(pair,v)==h+l+"Army 54 at (3,2). At the selected tile. GoTo inactive.\n"+z &&
                !Batch2Prompt(v).Contains(atGoal281),"The inactive and active readings were conflated.");
            v=Opening281();v.Meta.LoadId="fresh";
            Assert(Replay(pair,v)=="" && Batch2Prompt(v).Contains(atGoal281),
                "A current observation carried a previous load's ticket.");
        });
        run("R281 only a complete, visible player row and explicit flags supply the extra reading",()=>
        {
            var method=typeof(EnginePanelInspector).GetMethod("AtActiveGoal",
                System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!;
            string Cue(EmpireCompleteHumanView v,ArmyCompleteState a)=>(string)method.Invoke(null,new object[]{v,a})!;
            var first=Opening281();var actor=first.Military.OwnArmies[1];
            Assert(Cue(first,actor)==atGoal281 && Cue(Opening281(),actor)=="","Detached DTO reused.");
            actor.GoToDestinationTurn=2;actor.Units[0].MovementRatioExact=0m;actor.Units[0].MovementRatio=0;
            Assert(Cue(first,actor)==atGoal281,"Raw ETA or remaining MP was treated as a completion proof.");
            Action<EmpireCompleteHumanView,ArmyCompleteState>[] bad=[
                (v,a)=>v.Meta.BridgeVersion="0.6.19",(v,a)=>v.Meta.LoadId="",(v,a)=>v.Meta.GameId="",
                (v,a)=>v.Meta.IsAlive=false,(v,a)=>v.Meta.SeatObservationSequence=0,(v,a)=>v.Meta.CapturedAtUtc=default,
                (v,a)=>v.UnavailableSections.Add("Domain9.Military"),(v,a)=>a.OwnerEmpireIndex=0,
                (v,a)=>a.GoToDestinationTileIndex=24,(v,a)=>a.GoToDestinationTileIndex=null,
                (v,a)=>a.GoToDestinationTurn=null,(v,a)=>a.GoToDestinationTurn=-1,(v,a)=>a.GoToDestinationTurn=int.MaxValue,
                (v,a)=>a.OwnCondition.HasGoToAction=false,(v,a)=>a.OwnCondition.HasGoToAction=null,
                (v,a)=>a.OwnCondition.CanFurtherGoToAction=true,(v,a)=>a.OwnCondition.CanFurtherGoToAction=null,
                (v,a)=>a.OwnCondition.IsLockedByBattle=true,(v,a)=>a.OwnCondition.OwnRosterVerified=false,
                (v,a)=>a.NativeBattleIndex=0,(v,a)=>a.ViewerBattleSlot=0,(v,a)=>a.IsRetreating=true,
                (v,a)=>a.IsLocked=true,(v,a)=>a.IsAutoExplore=true,(v,a)=>a.State="Moving",
                (v,a)=>v.Map.ExploredHexTiles[23].VisibilityState="ExploredFogged",(v,a)=>a.Column=2,
                (v,a)=>v.Map.ExploredHexTiles[23].VisibleArmyGuid=0,(v,a)=>v.Map.ExploredHexTiles[22].VisibleArmyGuid=54,
                (v,a)=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[23]),(v,a)=>v.Map.HexTilesIncluded=false,
                (v,a)=>a.UnitsTotalCount++,(v,a)=>a.Units[0].UnitGuid=null,(v,a)=>a.Units[0].UnitGuid=45,
                (v,a)=>a.Units[0].MovementRatioExact=null,(v,a)=>a.Units[0].MovementRatio=1,
                (v,a)=>{a.Units.Add(a.Units[0]);a.UnitsTotalCount++;},(v,a)=>v.Military.OwnArmies[0].ArmyGuid=54,
                (v,a)=>v.Military.OwnArmies[0].TileIndex=23,(v,a)=>v.Military.VisibleForeignArmies.Add(new(){TileIndex=23}),
                (v,a)=>v.Military.OwnArmyCount++,(v,a)=>v.Military.OwnArmiesTotalCount++,
                (v,a)=>v.Military.OwnSquadrons.Add(new(){UnitCount=1,Units=[a.Units[0]]}),
                (v,a)=>v.Military.OwnArmies[0].UnitsTotalCount++,(v,a)=>v.Military.OwnArmies[0].OwnCondition.HasGoToAction=null,
                (v,a)=>a.Units.Clear(),(v,a)=>a.Units[0].UnitGuid=0,(v,a)=>v.Meta.WorldWidth=11];
            for(int i=0;i<bad.Length;i++){
                var v=Opening281();var a=v.Military.OwnArmies[1];bad[i](v,a);
                Assert(Cue(v,a)=="","R281 contradictory player reading "+i);
            }
        });
        run("R281 no other roster row, guide or history pays for a goal cue",()=>
        {
            var method=typeof(EnginePanelInspector).GetMethod("AddRouteChecks",
                System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!;
            const string row="- Army 54";const string compact=row+" | Units=1\r\n- Group follows";
            string Put(string s,int n)=>(string)method.Invoke(null,new object[]{s,n,new List<(string,string)>{(row,atGoal281)}})!;
            foreach(string input in new[]{row,compact}){
                int limit=input.Length+atGoal281.Length;
                Assert(Put(input,limit-1)==input && Put(input,limit)==input.Insert(row.Length,atGoal281),
                    "Truncated or misplaced goal cue.");
            }
            foreach(string other in new[]{row+"2","prefix"+row,row+"\n"+row,row[..^1],row+atGoal281})
                Assert(Put(other,500)==other,"Partial or repeated row received a cue.");
        });

        run("R280 wire: leading and trailing notices are within the signed order, the response clock is outside",()=>
        {
            var x=Move(Page(20),Page(25),"alerts",44,18,true);
            var d=x.Proof;
            string primary="SUCCESS: "+x.Outcome.AuditedActions.Single().Res.VerificationMessage;
            Assert(d.March!=null && d.MovementAlert!=null && d.OrderText is {Leading:not null,Trailing:not null} tag &&
                tag.Leading==d.MovementAlert && tag.Reply==ReadAlertBoundary.From(primary) &&
                x.Body=="- Current observation\n\n"+primary+"\n- Public changes this turn" && !d.HasFullBody(primary),
                "Wire280 signed order boundaries.");
            var rows=Start();Batch(rows,x);Clock(rows,x.Outcome.UpdatedView,Previous(399549));
            Assert(Intact(Wire(rows).Json,[x],tick+warning),"Wire280 unbound alert or clock.");
            rows[^1].Content=rows[^1].Content!.Replace("Public changes","Public readings",StringComparison.Ordinal);
            Assert(!Intact(Wire(rows).Json,[x],tick+warning),"Wire280 changed in-body suffix.");
            rows[^1].Content=x.Body+tick+warning.Replace("70%","71%",StringComparison.Ordinal);
            Assert(d.HasFullBody(rows[^1].Content) && !Intact(Wire(rows).Json,[x],tick+warning),
                "Wire280 a valid signed prefix certified an arbitrary external suffix.");
        });

        run("R280 wire: normal compaction and the final UTF8 refit preserve separate tool results",()=>
        {
            var slots=Mixed();
            List<LlmChatMessage> Pressure(int width)
            {
                var rows=Start(width);
                Batch(rows,slots);
                return rows;
            }

            var soft=Pressure(24000);
            var first=Budget.ApplyToolOutputsOnly(soft,policy.ContinuationTriggerChars,policy.ContinuationReadOnlyTargetChars,
                policy.ContinuationHardBudgetChars,policy.ContinuationRecentToolOutputsKeptVerbatim,policy.ContinuationMinCompactableReadOnlyChars);
            Assert(first.CompactedEntries>0 && soft[3].Content!.StartsWith("[Compacted earlier read-only") &&
                Intact(Wire(soft).Json,slots,""),"Wire280 normal character pass changed the current batch.");

            foreach(bool tooTight in new[]{false,true}){
                var rows=Pressure(13000);
                var initial=Budget.ApplyToolOutputsOnly(rows,policy.ContinuationTriggerChars,policy.ContinuationReadOnlyTargetChars,
                    policy.ContinuationHardBudgetChars,policy.ContinuationRecentToolOutputsKeptVerbatim,policy.ContinuationMinCompactableReadOnlyChars);
                Clock(rows,slots[^1].Outcome.UpdatedView,Previous(399549));
                var plan=tooTight ? limits with{EffectiveInputBudgetTokens=200} : limits;
                var payload=Wire(rows);var original=payload;
                var pre=RequestBudgetCheck.Measure(plan,1000000,xs,payload.Json)!;
                var post=pre.FitOlderTools(plan,xs,rows,Wire,ref payload);
                Assert(initial.CompactedEntries==0 && pre.PreflightViolation=="EstimatedInputCapExceeded" &&
                    post.WireCompaction is {Entries:>0} trial && trial.Applied==!tooTight &&
                    Intact(payload.Json,slots,tick+warning) && payload==Wire(rows) &&
                    payload.ToolSchemaChars==original.ToolSchemaChars,"Wire280 result block changed under serialized pressure.");
                if(tooTight){
                    var local=new LlmStreamCallResult{Attempts=1};
                    Assert(payload==original && post.BlockBeforeSend(local) && local.Attempts==0 &&
                        local.FinalTransportStage=="BudgetPreflight" && local.RequestPayloadJson=="" && local.WireMatches==false,
                        "Wire280 a failed refit was treated as a delivered prompt.");
                }else{
                    var retention=Budget.MeasureRetention(rows);
                    Budget.UpdateWireMetrics(rows,post,ref initial,ref retention);
                    Assert(post.PreflightViolation==null && post.CandidateUtf8Bytes==Encoding.UTF8.GetByteCount(payload.Json) &&
                        initial.Chars==Budget.MeasureContinuationChars(rows) && payload.Json!=original.Json && Matches(rows,payload.Json) &&
                        rows[3].Content!.StartsWith("[Compacted earlier read-only"),"Wire280 final candidate not remeasured.");
                }
            }
        });

        run("R280 wire: an oversized older action truncated by pass two cannot prove the original receipt",()=>
        {
            // Stress the fallback itself. This padding is not a possible step count or an asserted live receipt.
            var x=Move(Page(20,true),Page(25),"oversize",44,18);
            var rows=Start();Batch(rows,x);
            string huge="SUCCESS: "+lead+"\n"+new string('A',81000)+end;
            var proof=ToolDeliveryProof.Capture(huge,1,61,x.Before,x.Outcome.UpdatedView)!;
            int hugeSlot=rows.Count-1;
            rows[hugeSlot].Content=huge;
            var slots=Mixed();Batch(rows,slots);
            var result=Budget.ApplyToolOutputsOnly(rows);
            Assert(result.CompactedEntries==1 && rows[hugeSlot].Content!.Contains("compacted middle of earlier Round") &&
                !proof.HasFullBody(rows[hugeSlot].Content) && Intact(Wire(rows).Json,slots,""),
                "Wire280 kept a display fragment as a verified historical receipt.");
        });
    }
}
