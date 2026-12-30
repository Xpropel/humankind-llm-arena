using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunArrivalReadings281(Action<string,Action> run,Func<bool,EmpireCompleteHumanView> frame,
        Action<EmpireCompleteHumanView> mark)
    {
        const string first="Route outcomes unconfirmed for 1/2 selected armies. Check armyId=687. "+
            "Inspect view_panel(tab=\"military\") before another order. Do not resubmit automatically.";
        const string prefix="\nOwn observations T10 E0 F259 -> F275. ";
        const string right="Army 777 (1,32) -> (73,31). GoTo active, same destination.";
        const string left="Army 687 (0,32) -> (72,31). GoTo active, destination differs.";
        const string last=" Order effect and arrival remain unconfirmed.";
        void Check(string mode)
        {
            var a=frame(false);var b=frame(true);
            static void At(ArmyCompleteState army,int tile)
            {
                army.TileIndex=tile;army.Column=tile%76;army.Row=tile/76;
                army.GoToDestinationTileIndex=null;army.GoToDestinationTurn=null;
                army.OwnCondition.HasGoToAction=false;
            }
            foreach(var v in new[]{a,b}){
                bool post=v==b;
                var x=v.Military.OwnArmies.Single();
                x.GoToDestinationTurn=post?1:2;
                if(post)x.GoToDestinationTileIndex=2047;
                var y=new ArmyCompleteState{ArmyGuid=777,OwnerEmpireIndex=0,State="Idle",
                    TileIndex=post?2429:2433,Column=post?73:1,Row=post?31:32,
                    GoToDestinationTileIndex=2046,GoToDestinationTurn=post?1:2,UnitsTotalCount=1,
                    Units=[new(){UnitGuid=778,MovementRatio=post?0:1,MovementRatioExact=post?0:1}],
                    OwnCondition=new(){HasGoToAction=true,CanFurtherGoToAction=!post,OwnRosterVerified=true}};
                if(post && mode is ("inactive" or "both-ended" or "residual"))At(y,2046);
                if(post && mode=="both-ended")At(x,2045);
                v.Military.OwnArmies.Add(y);
                mark(v);
                v.Military.VisibleForeignArmyCount=v.Military.VisibleForeignArmiesTotalCount=0;
                for(int t=2045;t<=2048;t++)
                    if(!v.Map.ExploredHexTiles.Any(h=>h.TileIndex==t))
                        v.Map.ExploredHexTiles.Add(new(){TileIndex=t,Column=t%76,Row=t/76,VisibilityState="LiveVisible"});
            }
            var cmd=new GameActionCommandDto{ActionId="group",ActionType="further_actions",
                Parameters=new(){{"armyIds","687,777"},{"origins","2432,2433"}}};
            var ticket=new GameActionResultDto{ActionId="group",ActionType="further_actions",Succeeded=true,
                OrderType="OrderFurtherActions",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            var u=b.Military.OwnArmies[0];var z=b.Military.OwnArmies[1];
            var hex=b.Map.ExploredHexTiles;
            switch(mode){
                case "residual":z.GoToDestinationTurn=2;break;
                case "lost":u.GoToDestinationTileIndex=null;u.GoToDestinationTurn=null;break;
                case "prior-fog":a.Map.ExploredHexTiles.Single(h=>h.TileIndex==2047).VisibilityState="ExploredFogged";break;
                case "original-goal":hex.Single(h=>h.TileIndex==2045).VisibilityState="ExploredFogged";break;
                case "new-goal":hex.Single(h=>h.TileIndex==2047).VisibilityState="ExploredFogged";break;
                case "peer-goal":hex.Single(h=>h.TileIndex==2046).VisibilityState="ExploredFogged";break;
                case "ambiguous":hex.Add(hex.Single(h=>h.TileIndex==2045));break;
                case "duplicate-marker":hex.Single(h=>h.TileIndex==2047).VisibleArmyGuid=687;break;
                case "empty-peer-marker":hex[1].VisibleArmyGuid=0;break;
                case "different-owner":z.OwnerEmpireIndex=1;break;
                case "same-army":z.ArmyGuid=687;break;
                case "other-roster":z.Units[0].UnitGuid=800;break;
                case "unverified-list":u.OwnCondition.OwnRosterVerified=false;break;
                case "incomplete":z.UnitsTotalCount++;break;
                case "cross-roster":z.Units[0].UnitGuid=688;break;
                case "missing-name":z.Units[0].DefinitionName="";break;
                case "shared-goal":u.GoToDestinationTileIndex=2046;break;
                case "two-differ":z.GoToDestinationTileIndex=2048;break;
                case "active-at-goal":u.GoToDestinationTileIndex=u.TileIndex;break;
                case "lost-estimate":u.GoToDestinationTurn=null;break;
                case "locked":z.IsLocked=true;break;
                case "battle":u.ViewerBattleSlot=0;break;
                case "retreat":u.IsRetreating=true;break;
                case "auto":u.IsAutoExplore=true;break;
                case "repeatable":u.OwnCondition.CanFurtherGoToAction=true;break;
                case "unknown":u.OwnCondition.HasGoToAction=null;break;
                case "incomplete-view":a.UnavailableSections.Add("Domain9.Military");break;
                case "another-load":b.Meta.LoadId+="X";break;
                case "another-turn":b.Meta.Turn++;break;
                case "same-time":b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                case "same-observation":b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;break;
                case "same-frame":b.Meta.SandboxFrame=a.Meta.SandboxFrame;break;
                case "other-receipt":ticket.ActionId="other";break;
                case "different-origin":cmd.Parameters["origins"]="2433,2432";break;
                case "wrong-group":cmd.Parameters["armyIds"]="777,687";break;
                case "no-post":ticket.PostOrderResponseValue=null;break;
                case "unknown-path":ticket.PathResultStatus="Fail";break;
                case "timeout":ticket.IsTimeout=true;break;
            }
            var r=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b);
            var message=r.Feedback;
            if(mode=="both-ended"){
                Assert(r.Outcome==OrderOutcomeKind.Applied && message.Split("At destination, route ended.").Length==3 &&
                    message.Split("\nOwn routes F").Length==2 && !message.Contains(prefix),"Two real endpoints lost.");
                return;
            }
            Assert(r.Outcome==OrderOutcomeKind.PendingOrUnverified && !message.Contains("\nOwn routes F") &&
                !message.Contains("At destination") && !message.Contains("SUCCESS"),"Changed group adjudication.");
            if(mode is not ("active" or "inactive")){
                Assert(!message.Contains("\nOwn observations") && !message.Contains("destination differs."),"Unbound reading.");
                if(mode is "lost" or "new-goal" or "prior-fog")Assert(message==first,"Original notice changed.");
                return;
            }
            string expected=first+prefix+left+" "+(mode=="active"?right:"Army 777 (1,32) -> (70,26). GoTo inactive.")+last;
            Assert(message==expected && !message.Contains("2047") && !message.Contains("71,26"),"Wrong actor or target disclosure.");
            string body="WARNING [PendingOrUnverified] "+message;
            const string args="{\"op\":\"continue_routes\",\"armyIds\":\"687,777\"}";
            ticket.OutcomeKind=r.Outcome;ticket.VerificationMessage=message;
            var proof=ToolDeliveryProof.Capture(body,0,10,a,b,"army_upkeep",args,action:"group")!;
            Assert(proof.BodyChars==body.Length && !proof.HasFullBody(body.Replace("777","778")) &&
                proof.InputObservation==42 && proof.ReturnedObservation==43,"Wrong response signature.");
            // Exercise the local payload only. Never create a client or submit a request.
            bool final=mode=="inactive";
            var prior=new List<LlmToolCall>{new(){Name="army_upkeep",Id="group",ArgumentsJson=args}};
            if(!final)prior.Add(new(){Name="view_panel",Id="panel",ArgumentsJson="{\"tab\":\"military\"}"});
            List<LlmChatMessage> rows=[new(){Role="system",Content="S"},new(){Role="user",Content="U"},
                new(){Role="assistant",ToolCalls=EmpireTurnToolSession.SanitizeToolCallsForHistory(prior)},
                new(){Role="tool",Name="army_upkeep",ToolCallId="group",Content=body}];
            if(!final)rows.Add(new(){Role="tool",Name="view_panel",ToolCallId="panel",Content="panel body"});
            EmpireTurnToolSession.ReportRemainingResponses(rows,b,0,10,5,80,false);
            var profile=new LlmEndpointProfile{ProviderName="XS",Model="deepseek-v4.1-flash-1214",ReasoningEffort="max",
                MaxOutputTokens=393216,RequireServedModelMatch=true,Stream=false,ParallelToolCalls=true};
            object[] tools=[TurnToolCatalog.AllSpecs["army_upkeep"].OpenAiDefinition,TurnToolCatalog.AllSpecs["view_panel"].OpenAiDefinition];
            using var payload=JsonDocument.Parse(OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,rows,false,tools,"auto",true));
            var m=payload.RootElement.GetProperty("messages");
            var echo=m[2].GetProperty("tool_calls")[0];
            const string clock="\n\n[T10 E0 turn response 5/80] 76 response(s) left including this one.";
            var sent=m[3].GetProperty("content").GetString();
            Assert(m.GetArrayLength()==rows.Count && echo.GetProperty("id").GetString()=="group" &&
                echo.GetProperty("function").GetProperty("arguments").GetString()==args &&
                m[3].GetProperty("tool_call_id").GetString()=="group" && proof.HasFullBody(sent) &&
                sent==body+(final?clock:"") && (final || m[4].GetProperty("content").GetString()=="panel body"+clock),
                "The next round changed the signed slot or placed the response clock on the wrong tool.");
            var output=new ToolProcessOutcome(false,body,[(cmd,ticket)],b,"PendingOrUnverified");
            var history=new PreviousMoveHistory();
            history.Observe(new(){ToolName="army_upkeep",ToolCallId="group",Turn=10,Round=4,EmpireIndex=0,
                ProviderCallSequence=28,ReceiptId="00000000000000000000000000000001",ArgumentsJson=args,
                OrderRows=1,VerifiedActions=0,PendingVerification=true,Delivery=proof,
                Observation=PlayerOrderObservation.Capture(0,10,a,output)},a,output,true);
            b.Meta.Turn=11;b.Meta.SandboxFrame++;b.Meta.CapturedAtUtc=b.Meta.CapturedAtUtc.AddSeconds(1);
            b.Meta.SeatObservationSequence++;
            Assert(history.Opening(b,0,11)=="","Pending group became a next-turn order.");
        }
        foreach(string mode in new[]{"active","inactive","both-ended","lost","prior-fog","original-goal","new-goal",
            "peer-goal","ambiguous","duplicate-marker","empty-peer-marker","different-owner","same-army",
            "other-roster","unverified-list","incomplete","cross-roster","missing-name","shared-goal","two-differ",
            "active-at-goal","lost-estimate","locked","battle","retreat","auto","repeatable","unknown","incomplete-view",
            "another-load","another-turn","same-time","same-observation","same-frame","other-receipt",
            "different-origin","wrong-group","no-post","unknown-path","timeout","residual"})
            run("R281 pending route readings "+mode,()=>Check(mode));
    }
}
