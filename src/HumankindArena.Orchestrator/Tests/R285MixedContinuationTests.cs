using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMixedContinuation285(Action<string,Action> run,
        Func<bool,EmpireCompleteHumanView> frame,Action<EmpireCompleteHumanView> mark)
    {
        const string args="{\"op\":\"continue_routes\",\"armyIds\":\"687,777\"}";
        const string resumed="Same goal active. Arrival unconfirmed.";
        const string ended="Off target. GoTo inactive. Cause unknown.";
        const string reached="At the selected tile. GoTo inactive.";
        var profile=new LlmEndpointProfile{ProviderName="XS",Model="deepseek-v4.1-flash-1214",ReasoningEffort="max",
            MaxOutputTokens=393216,RequireServedModelMatch=true,Stream=false,ParallelToolCalls=true};
        object[] tools=[TurnToolCatalog.AllSpecs["army_upkeep"].OpenAiDefinition,TurnToolCatalog.AllSpecs["view_panel"].OpenAiDefinition];

        EmpireCompleteHumanView Page(int step,string mode)
        {
            bool post=step>0;
            var v=frame(post);v.Meta.BridgeVersion="0.6.20";
            if(step==2){
                v.Meta.Turn=11;v.Meta.SandboxFrame=302;v.Meta.SeatObservationSequence=51;v.Meta.IsReady=false;
            }
            var x=v.Military.OwnArmies[0];
            x.GoToDestinationTurn=2;
            var y=new ArmyCompleteState{ArmyGuid=777,OwnerEmpireIndex=0,State="Idle",
                TileIndex=post?2429:2433,Column=post?73:1,Row=post?31:32,
                GoToDestinationTileIndex=2046,GoToDestinationTurn=2-step,UnitsTotalCount=1,
                Units=[new(){UnitGuid=778,MovementRatio=step==1?0:1,MovementRatioExact=step==1?0:1}],
                OwnCondition=new(){HasGoToAction=true,CanFurtherGoToAction=!post,OwnRosterVerified=true}};
            static void Stop(ArmyCompleteState z)
            {
                z.GoToDestinationTileIndex=null;z.GoToDestinationTurn=null;
                z.OwnCondition.HasGoToAction=false;z.OwnCondition.CanFurtherGoToAction=false;
            }
            if(post && mode=="reverse"){
                x.GoToDestinationTurn=2-step;x.OwnCondition.CanFurtherGoToAction=step==2;
                Stop(y);
            }else if(post)Stop(x);
            if(post && mode=="ordinary"){x.TileIndex=2045;x.Column=69;x.Row=26;}
            if(step==2 && mode!="reverse"){
                y.OwnCondition.CanFurtherGoToAction=mode!="waiting";
                if(mode is "inactive" or "at-goal" or "residual" or "off-eligible")Stop(y);
                if(mode is "at-goal" or "active-at-goal"){y.TileIndex=2046;y.Column=70;y.Row=26;}
                if(mode is "moved" or "hidden-return"){y.TileIndex=2427;y.Column=71;y.Row=31;}
            }
            if(mode=="single")v.Military.OwnArmies.Clear();
            v.Military.OwnArmies.Add(y);
            mark(v);
            v.Military.VisibleForeignArmyCount=v.Military.VisibleForeignArmiesTotalCount=0;
            foreach(int tile in new[]{2045,2046,2047,2429})
                if(!v.Map.ExploredHexTiles.Any(h=>h.TileIndex==tile))
                    v.Map.ExploredHexTiles.Add(new(){TileIndex=tile,Column=tile%76,Row=tile/76,VisibilityState="LiveVisible"});
            return v;
        }

        void Check(string mode,string? expected)
        {
            var a=Page(0,mode);var b=Page(1,mode);var v=Page(2,mode);
            var cmd=new GameActionCommandDto{ActionId="group",ActionType="further_actions",
                Parameters=new(){{"armyIds","687,777"},{"origins","2432,2433"}}};
            var ticket=new GameActionResultDto{ActionId="group",ActionType="further_actions",Succeeded=true,
                OrderType="OrderFurtherActions",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            string callArgs=args;
            if(mode=="single"){
                cmd.Parameters["armyIds"]="777";cmd.Parameters["origins"]="2433";
                callArgs=args.Replace("687,777","777");
            }
            var r=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b);
            Assert(r.Outcome==OrderOutcomeKind.Applied &&
                r.Feedback.Contains("continue_routes cannot resume this army.")==(mode is not ("ordinary" or "single")) &&
                r.Feedback.Contains("Route still active, destination not reached."),"Mixed receipt fixture failed.");
            ticket.OutcomeKind=r.Outcome;ticket.VerificationMessage=r.Feedback;
            string body="SUCCESS: "+r.Feedback;
            var result=new ToolProcessOutcome(true,body,[(cmd,ticket)],b);
            var proof=ToolDeliveryProof.Capture(body,0,10,a,b,"army_upkeep",callArgs,action:"group")!;
            var row=new ToolCallAuditLine{ToolName="army_upkeep",ToolCallId="group",Turn=10,Round=4,EmpireIndex=0,
                ProviderCallSequence=28,ReceiptId="00000000000000000000000000000001",ArgumentsJson=callArgs,
                OrderRows=1,VerifiedActions=1,PendingVerification=false,Succeeded=true,Delivery=proof,
                Observation=PlayerOrderObservation.Capture(0,10,a,result)};
            var h=new PreviousMoveHistory();
            switch(mode){
                case "missing-receipt":row.ReceiptId=null;break;
                case "target":row.TargetKey="777";break;
                case "wrong-input":row.ArgumentsJson=args.Replace("687,777","777,687");break;
                case "wrong-proof":row.Delivery=ToolDeliveryProof.Capture(body+"x",0,10,a,b,"army_upkeep",callArgs,action:"group");break;
                case "wrong-command":cmd.ActionId="other";break;
                case "pending":row.PendingVerification=true;break;
                case "no-observation":row.Observation=null;break;
                case "different-vm":ticket.VerificationMessage+="!";break;
                case "post":ticket.PostOrderResponseValue=null;break;
                case "prior-fog":a.Map.ExploredHexTiles.Single(k=>k.TileIndex==2045).VisibilityState="ExploredFogged";break;
                case "stop-marker":b.Map.ExploredHexTiles[0].VisibleArmyGuid=0;break;
                case "peer-marker":b.Map.ExploredHexTiles[1].VisibleArmyGuid=0;break;
                case "prior-changed":b.Military.OwnArmies[1].Units[0].UnitGuid=700;break;
                case "prior-residual":b.Military.OwnArmies[0].GoToDestinationTurn=1;break;
            }
            h.Observe(row,mode=="no-before"?null:a,result,mode!="wake");
            if(mode=="duplicate")h.Observe(row,a,result,true);
            if(mode is "intervening" or "read" or "other-seat"){
                var other=new ToolCallAuditLine{ToolName=mode=="read"?"view_panel":"save_notes",
                    Turn=10,EmpireIndex=mode=="other-seat"?1:0,ToolCallId="other"};
                var later=new ToolProcessOutcome(true,"separate",[],b);
                if(mode!="read")later.AuditedActions.Add((new(){ActionType="save_notes",ActionId="other"},new()));
                h.Observe(other,b,later,true);
            }
            var u=v.Military.OwnArmies.Single(k=>k.ArmyGuid==(mode=="reverse"?687UL:777UL));
            var cells=v.Map.ExploredHexTiles;
            switch(mode){
                case "load":v.Meta.LoadId+="x";break;
                case "game":v.Meta.GameId+="x";break;
                case "empire":v.Meta.EmpireGuid++;break;
                case "seat":v.Meta.EmpireIndex=1;break;
                case "expired":v.Meta.Turn++;break;
                case "frame":v.Meta.SandboxFrame=275;break;
                case "clock":v.Meta.CapturedAtUtc=b.Meta.CapturedAtUtc;break;
                case "sequence":v.Meta.SeatObservationSequence=43;break;
                case "ready":v.Meta.IsReady=true;break;
                case "goal-fog":cells.Single(k=>k.TileIndex==2046).VisibilityState="ExploredFogged";break;
                case "hidden-return":cells.Single(k=>k.TileIndex==2429).VisibilityState="ExploredFogged";break;
                case "conflict":cells.Add(cells[1]);break;
                case "alias":cells.Add(new(){TileIndex=2048,Column=70,Row=26,VisibilityState="LiveVisible"});break;
                case "unmarked":cells[1].VisibleArmyGuid=0;break;
                case "roster":u.Units[0].UnitGuid=700;break;
                case "copied":u.Units[0].UnitGuid=688;break;
                case "fight":u.OwnCondition.IsLockedByBattle=true;break;
                case "order":u.GoToDestinationTileIndex=2047;break;
                case "unknown":u.OwnCondition.CanFurtherGoToAction=null;break;
                case "missing-eta":u.GoToDestinationTurn=null;break;
                case "residual":u.GoToDestinationTurn=1;break;
                case "off-eligible":u.OwnCondition.CanFurtherGoToAction=true;break;
                case "no-domain":v.UnavailableSections.Add("Domain9.Military");break;
            }
            var ordinary=h.Opening(v,0,v.Meta.Turn);
            Assert(mode is "ordinary" or "single" ? ordinary.Contains("Army 777 at (73,31). GoTo active") : ordinary=="",
                "An optional reading displaced a regular suffix.");
            string label=FormattableString.Invariant($"- **Own Army `armyId=\"{u.ArmyGuid}\"`** @ **({u.Column},{u.Row})** Terr#1 | MP=1");
            if(u.OwnCondition.HasGoToAction==true)
                label+=mode=="reverse"?", GoTo=`(69,26)` [DestinationTurn=0]":", GoTo=`(70,26)` [DestinationTurn=0]";
            if(mode=="hidden-row")label="Army omitted";
            if(mode=="bad-hud")label=label.Replace("70,26","69,26");
            if(mode=="repeat-hud")label+="\n"+label;
            if(mode=="duplicate-tag")label+="\n[Own moves T10]";
            string assembled="[L2.9]\n"+label+"\n";
            string prompt=assembled+(mode=="other-opening"?"[Expired panel reads]":"");
            var report=PromptBudget.Measure(assembled);
            if(mode=="guard")report.GuardLevel=1;
            if(mode=="cap")report.SoftBudgetCharsOverride=assembled.Length;
            var policy=PromptBudgetPolicy.FromExplicitEffectiveInputTokens(570784);
            var limit=new EmpireTurnToolSession.SessionBudgetResolution(policy,393216,mode=="wire"?1:570784,"EqualBudgetResearch");
            List<LlmChatMessage> rows=[new(){Role="system",Content="S"},new(){Role="user",Content=prompt}];
            if(mode=="third-message")rows.Add(new(){Role="user",Content="Extra"});
            string original=prompt;
            bool offered=h.AppendAfterStop(mode!="priority",0,v.Meta.Turn,v,profile,limit,1000000,tools,rows,
                ref prompt,mode=="offset"?0:prompt.Length,assembled,report);
            Assert(offered==(expected!=null) && prompt==rows[1].Content && prompt.StartsWith(original,StringComparison.Ordinal),
                "Unexpected suppression or changed base "+mode);
            string tail=prompt[original.Length..];
            if(expected==null)Assert(tail=="","Partial optional reading "+mode);
            else{
                string wanted=FormattableString.Invariant($"\n[Own moves T10, checked at T11 E0 F302]\nArmy {u.ArmyGuid} at ({u.Column},{u.Row}). ")+
                    (mode=="reverse"?"After continue_routes F275 (72,31), goal (69,26). ":"After continue_routes F275 (73,31), goal (70,26). ")+
                    expected+" Do not repeat orders to check progress.\n";
                Assert(tail==wanted && tail.Length<=256 && proof.HasFullBody(body),"Mixed actor or time evidence "+mode);
                using var json=JsonDocument.Parse(OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,rows,false,tools,"auto",true));
                Assert(json.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()==prompt,"Missing local wire suffix.");
            }
            string retry=assembled;
            rows=[new(){Role="system",Content="S"},new(){Role="user",Content=retry}];
            Assert(!h.AppendAfterStop(true,0,11,Page(2,"active"),profile,
                new(policy,393216,570784,"EqualBudgetResearch"),1000000,tools,rows,ref retry,retry.Length,assembled,
                PromptBudget.Measure(assembled)) && retry==assembled,"An old route resurfaced.");
        }

        foreach(var mode in new[]{"active","reverse","waiting","read","other-seat","moved","inactive","at-goal"})
            run("R285 continuing peer observation "+mode,()=>Check(mode,mode=="inactive"?ended:mode=="at-goal"?reached:resumed));
        foreach(var mode in new[]{"single","ordinary","missing-receipt","target","wrong-input","wrong-proof","wrong-command","pending",
            "no-observation","different-vm","post","prior-fog","stop-marker","peer-marker","prior-changed","prior-residual",
            "no-before","wake","duplicate","intervening","load","game","empire","seat","expired","frame","clock","sequence",
            "ready","goal-fog","hidden-return","conflict","alias","unmarked","roster","copied","fight","order","unknown","missing-eta",
            "residual","off-eligible","no-domain","hidden-row","bad-hud","repeat-hud","duplicate-tag","other-opening","guard",
            "cap","wire","third-message","priority","offset"})
            run("R285 mixed group declined "+mode,()=>Check(mode,null));
    }
}
