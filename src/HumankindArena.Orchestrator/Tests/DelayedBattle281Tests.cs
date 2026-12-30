using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;
using Session281=HumankindArena.Orchestrator.EmpireTurnToolSession;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed record RouteCase281(EmpireCompleteHumanView Before,EmpireCompleteHumanView Mid,
        EmpireCompleteHumanView After,LlmCallAuditRecord Source,ToolCallAuditLine[] Rows,
        ToolProcessOutcome[] Results,List<LlmChatMessage> Messages,DynamicToolPaletteSnapshot Menu);

    private static void RunDelayedBattle281(Action<string,Action> run)
    {
        const string token="abcdef1234567890abcdef1234567890";
        const string added=" Own army 2425 was on approach at F96. The F99 observation attached to auto_explore shows matching battle 5307 in Confirmation. Outcome unknown.";
        const string mount="Synthetic change of menu";
        static DateTimeOffset At(int n)=>DateTimeOffset.UnixEpoch.AddDays(300).AddSeconds(n);
        static EmpireCompleteHumanView View(int phase)
        {
            var v=TacticalView(2);
            var m=v.Meta;
            m.EmpireGuid=532;m.IsAlive=true;m.IsReady=false;m.Turn=65;m.BridgeVersion="0.6.20";
            m.SandboxFrame=phase==0?91:phase==1?96:99;m.SeatObservationSequence=65+phase;
            m.CapturedAtUtc=At(2+phase*2);m.WorldWidth=76;m.WorldHeight=43;
            v.Map.TotalWorldTiles=76*43;v.Map.VisibleTileCount=4;
            v.Map.ExploredHexTiles=[];
            int own=phase==0?2016:1939;
            foreach(int t in new[]{2016,1939,1863,45})
                v.Map.ExploredHexTiles.Add(new(){TileIndex=t,Column=t%76,Row=t/76,TerritoryIndex=8,
                    VisibilityState="LiveVisible",VisibleArmyGuid=t==own?2425UL:t==1863?3192UL:t==45?1758UL:0UL});
            var mil=v.Military;
            mil.OwnArmies=[
                new(){ArmyGuid=2425,OwnerEmpireIndex=2,TileIndex=own,Column=own%76,Row=own/76,TerritoryIndex=8,
                    UnitsTotalCount=1,Units=[new(){UnitGuid=4512}],IsLocked=phase==2,ViewerBattleSlot=phase==2?0:null,
                    GoToDestinationTileIndex=phase==1?1863:null,OwnCondition=new(){OwnRosterVerified=true,
                        HasGoToAction=phase==1,IsLockedByBattle=phase==2}},
                new(){ArmyGuid=1758,OwnerEmpireIndex=2,TileIndex=45,Column=45,Row=0,TerritoryIndex=8,
                    UnitsTotalCount=1,Units=[new(){UnitGuid=4513}],IsLocked=false,IsAutoExplore=phase==2,
                    OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false,AwakeState="Awake"}}];
            mil.VisibleForeignArmies=[new(){ArmyGuid=3192,OwnerEmpireIndex=1,TileIndex=1863,Column=39,Row=24,
                TerritoryIndex=8,ViewerBattleSlot=phase==2?0:null}];
            mil.ActiveBattles=[];
            if(phase==2)mil.ActiveBattles.Add(new(){BattleGuid=5307,BattleType="Normal",BattleState="Confirmation",
                BattleTileIndex=1863,BattleColumn=39,BattleRow=24,CurrentRound=-1,ViewerBattleSlot=0,IsAmbush=false,
                AttackerEmpireIndex=2,DefenderEmpireIndex=1,AttackerMainArmyGuid=2425,DefenderMainArmyGuid=3192,
                AttackerConfirmationReady=false,OwnEngagementReceipt=token,
                Reinforcements=[new(){ArmyGuid=1758,EmpireIndex=2,OwnCandidate=true,CanJoin=false,IsVisibleToViewer=true}],
                ViewerTurn=new(){EmpireIndex=2,BattleState="Confirmation",CurrentTurn=0,ViewerRole="Attacker",OwnGroupRole="Attacker",
                    OwnContenderVerified=true,PlayerControlEnabled=true,ForceAIControl=false,RequireManualBattles=true,
                    CanConfirmNow=true,OwnConfirmationReady=false}});
            return v;
        }

        static RouteCase281 Make()
        {
            var a=View(0);var b=View(1);var c=View(2);
            var batch=new LlmStreamCallResult{Succeeded=true,ToolCalls=[
                new(){Name="attack",Id="abc1",ArgumentsJson="""{"armyId":"2425","mode":"move","targetId":"3192","maxTurns":2,"acceptHostileAtDestination":true}"""},
                new(){Name="auto_explore",Id="abc2",ArgumentsJson="""{"armyId":"1758","enabled":true}"""}]};
            var call=new LlmCallAuditRecord{EmpireIndex=2,Turn=65,Round=12,SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",
                Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,Attempts=1,StreamRequested=false,
                FinishReason="tool_calls",CallSequence=34,TimestampUtc=At(1),RequestSha256=new string('A',64),
                ReturnedToolDigests=ProviderToolReceipt.Digests(batch),ActiveTools=["attack","auto_explore","end_turn"],
                BudgetCheck=new("EqualBudgetResearch",570000,393216,1000000,250,null,100,null)};
            List<LlmChatMessage> messages=[new(){Role="system",Content="Synthetic"},new(){Role="user",Content="Panel"},
                new(){Role="assistant",ToolCalls=Session281.SanitizeToolCallsForHistory(batch.ToolCalls)}];
            var rows=new ToolCallAuditLine[2];
            var results=new ToolProcessOutcome[2];
            for(int i=0;i<2;i++)
            {
                var step=batch.ToolCalls[i];
                var before=i==0?a:b;var after=i==0?b:c;
                var cmd=new GameActionCommandDto{ActionId=step.Id,ActionType=i==0?"goto_and_create_battle":"toggle_auto_explore",
                    Parameters=i==0?new(){["attackerArmyGuid"]="2425",["targetGuid"]="3192",["maxTurns"]="2",["acceptHostileAtDestination"]="true"}
                                   :new(){["armyGuid"]="1758",["enabled"]="true"}};
                var r=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                    OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                    OrderType=i==0?"OrderGoToAndCreateBattle":"OrderToggleAutoExplore"};
                if(i==0){r.SubmittedTargetKind="Army";r.SubmittedTargetTile=1863;r.EngagementReceipt=token;}
                var outcome=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd,r,before,after);
                Assert(outcome.Outcome==OrderOutcomeKind.Applied,"Synthetic source needs a verified route or setting");
                r.OutcomeKind=outcome.Outcome;r.VerificationMessage=outcome.Feedback;
                var result=new ToolProcessOutcome(true,"SUCCESS: "+outcome.Feedback,[(cmd,r)],after);
                if(i==1)result=result.AppendTurnAlert("- **[LIVE SIMULTANEOUS-TURN ACTIVE BATTLE ALERT]**: 5307\n  - Telemetry: Synthetic");
                results[i]=result;
                string body=result.Feedback;
                rows[i]=new(){ToolCallId=step.Id,ToolName=step.Name,ArgumentsJson=step.ArgumentsJson,
                    TimestampUtc=At(i==0?5:7),Turn=65,Round=12,EmpireIndex=2,ProviderCallSequence=34,
                    Succeeded=true,OrderRows=1,VerifiedActions=1,ReceiptId=new string(i==0?'b':'c',32),
                    Delivery=ToolDeliveryProof.Capture(body,2,65,before,after,step.Name,step.ArgumentsJson,action:step.Id),
                    Observation=PlayerOrderObservation.Capture(2,65,before,result)};
                messages.Add(new(){Role="tool",Name=step.Name,ToolCallId=step.Id,Content=body});
            }
            var template=JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs["battle_command"].OpenAiDefinition)!.AsObject();
            var fn=template["function"]!.AsObject();
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("battle_command",fn["parameters"]!.AsObject(),c,true,false);
            fn["description"]="Existing";
            var menu=new DynamicToolPaletteSnapshot{ActiveToolNames=["battle_command"],OpenAiTools=[template]};
            return new(a,b,c,call,rows,results,messages,menu);
        }

        static NextReceiptMenu Observe(RouteCase281 f,bool post=true)
        {
            var pending=new NextReceiptMenu();
            pending.Observe(f.Source,f.Rows[0],f.Before,f.Results[0],f.Results[0].Feedback,0);
            pending.Observe(f.Source,f.Rows[1],f.Mid,f.Results[1],f.Results[1].Feedback,1);
            f.Messages[^1].Content+="\n"+mount;
            if(post)pending.Placed(f.Messages,mount);
            Session281.ReportRemainingResponses(f.Messages,f.After,2,65,13,80,false,true);
            return pending;
        }

        static DynamicToolPaletteSnapshot? Take(RouteCase281 f,NextReceiptMenu x,int seat=2,int turn=65,int round=13)=>
            x.Take(f.Menu,f.After,f.Messages,seat,turn,round);
        static BattleCompleteState Fight(RouteCase281 f)=>f.After.Military.ActiveBattles.Single();
        static JsonNode Fn(DynamicToolPaletteSnapshot menu)=>((JsonObject)menu.OpenAiTools[0])["function"]!;
        static void Reject(Action<RouteCase281> edit,bool after=false)
        {
            var f=Make();
            if(!after)edit(f);
            var p=Observe(f);
            if(after)edit(f);
            // Some controls deliberately alter the description or selectors. A rejected cue
            // must leave the entire supplied menu intact, including those prior changes.
            string before=JsonSerializer.Serialize(f.Menu);
            Assert(Take(f,p)==null && JsonSerializer.Serialize(f.Menu)==before,"Unexpected battle link");
        }

        run("DelayedBattle281. Route stays a route, secondary candidate and other settings imply no joining",()=>
        {
            var f=Make();
            string route=f.Results[0].Feedback;
            string setting=f.Results[1].Feedback;
            Assert(route.Length==212 && route.Contains("Combat has not been verified.") && !route.Contains("3192") &&
                !route.Contains("5307") && setting.Contains("This confirms the setting only.") &&
                setting.Contains("[NEW ACTIVE BATTLE ALERT]") && setting.Contains("[LIVE SIMULTANEOUS-TURN ACTIVE BATTLE ALERT]"),
                "The baseline must be the original route and separate setting with both alert layers");
            var x=Observe(f);
            string prior=JsonSerializer.Serialize(f.Messages);
            var note=Take(f,x);
            Assert(note!=null && Fn(note!)["description"]!.GetValue<string>()=="Existing"+added &&
                Fn(f.Menu)["description"]!.GetValue<string>()=="Existing" && Take(f,x)==null &&
                prior==JsonSerializer.Serialize(f.Messages) && f.Results[0].Feedback==route && f.Results[1].Feedback==setting &&
                f.Rows[0].Delivery!.HasFullBody(f.Messages[^2].Content) && f.Rows[1].Delivery!.HasFullBody(f.Messages[^1].Content),
                "Never rewrite issued facts, the message history, or the shared palette");
            foreach(bool? join in new bool?[]{true,false,null})
            {
                var q=Make();var cue=Observe(q);
                if(join.HasValue)Fight(q).Reinforcements[0].CanJoin=join.Value;else Fight(q).Reinforcements.Clear();
                Assert(Fn(Take(q,cue)!)["description"]!.GetValue<string>()=="Existing"+added,
                    "Reinforcement availability is not a main-army proof");
            }
        });

        run("DelayedBattle281. One exact pair, one participant battle and an unchanged current observation",()=>
        {
            foreach(var edit in new Action<RouteCase281>[]{
                f=>Fight(f).AttackerMainArmyGuid=1758,
                f=>{Fight(f).AttackerMainArmyGuid=1758;Fight(f).Reinforcements[0].ArmyGuid=2425;},
                f=>Fight(f).Reinforcements[0].ArmyGuid=2425,
                f=>Fight(f).DefenderMainArmyGuid=3193,f=>Fight(f).DefenderMainArmyGuid=0,
                f=>Fight(f).DefenderEmpireIndex=0,f=>Fight(f).AttackerEmpireIndex=1,
                f=>Fight(f).OwnEngagementReceipt=new string('d',32),
                f=>Fight(f).OwnEngagementReceipt=null!,f=>Fight(f).BattleGuid++,
                f=>Fight(f).ViewerTurn.EmpireIndex=1,f=>Fight(f).ViewerTurn.ViewerRole="Reinforcement",
                f=>Fight(f).ViewerTurn.OwnContenderVerified=false,f=>Fight(f).ViewerTurn.OwnConfirmationReady=true,
                f=>Fight(f).AttackerConfirmationReady=true,f=>Fight(f).ViewerTurn.CanConfirmNow=false,
                f=>Fight(f).ViewerTurn.ForceAIControl=true,f=>Fight(f).ViewerTurn.PlayerControlEnabled=false,
                f=>Fight(f).BattleType="Siege",f=>Fight(f).IsAmbush=null,f=>Fight(f).IsFinished=true,
                f=>Fight(f).ViewerBattleSlot=1,f=>Fight(f).NativeBattleIndex=0,f=>Fight(f).CurrentRound=2,
                f=>f.After.Military.ActiveBattles.Add(Fight(f)),f=>f.After.Military.ActiveBattles.Clear(),
                f=>f.After.Military.OwnArmies[0].ViewerBattleSlot=null,
                f=>f.After.Military.OwnArmies[0].OwnCondition.IsLockedByBattle=false,
                f=>f.After.Military.OwnArmies.Add(f.After.Military.OwnArmies[0]),
                f=>f.After.Meta.GameId="other",f=>f.After.Meta.LoadId="other",f=>f.After.Meta.EmpireGuid++,
                f=>f.After.Meta.SandboxFrame++,f=>f.After.Meta.SeatObservationSequence++,
                f=>f.After.Meta.CapturedAtUtc=At(7),f=>f.After.Meta.Turn++,f=>f.After.Meta.EmpireIndex=0,
                f=>f.After.Meta.IsReady=true,f=>f.After.UnavailableSections.Add("Domain9.Military")
            })Reject(edit,true);
        });

        run("DelayedBattle281. Fog, reused action, false order or a broken handoff never creates a link",()=>
        {
            foreach(var edit in new Action<RouteCase281>[]{
                f=>f.Before.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged",
                f=>f.Before.Map.ExploredHexTiles[2].VisibleArmyGuid=0,
                f=>f.Before.Military.VisibleForeignArmies[0].OwnerEmpireIndex=0,
                f=>f.Before.Military.VisibleForeignArmies.Add(f.Before.Military.VisibleForeignArmies[0]),
                f=>f.Mid.Military.OwnArmies[0].GoToDestinationTileIndex=45,
                f=>f.Mid.Military.OwnArmies[0].OwnCondition.HasGoToAction=false,
                f=>f.Mid.Military.ActiveBattles.Add(Fight(f)),f=>f.Mid.Meta.EmpireGuid++,
                f=>f.Mid.Military.OwnArmies[1].IsAutoExplore=true,
                f=>f.Results[0].AuditedActions[0].Res.EngagementReceipt=Guid.Empty.ToString("N"),
                f=>f.Results[0].AuditedActions[0].Res.SubmittedTargetTile=1939,
                f=>f.Results[0].AuditedActions[0].Cmd.Parameters["attackerArmyGuid"]="1758",
                f=>f.Results[0].AuditedActions[0].Cmd.Parameters["acceptHostileAtDestination"]="false",
                f=>f.Results[1].AuditedActions[0].Cmd.Parameters["armyGuid"]="2425",
                f=>f.Results[1].AuditedActions[0].Res.PostOrderResponseValue=2,
                f=>f.Results[0].AuditedActions[0].Res.OutcomeKind=OrderOutcomeKind.PendingOrUnverified,
                f=>f.Results[1].AuditedActions[0].Res.VerificationMessage+=" ",
                f=>f.Rows[0].ProviderCallSequence++,f=>f.Rows[1].ReceiptId=f.Rows[0].ReceiptId,
                f=>f.Rows[1].ToolCallId=f.Rows[0].ToolCallId,f=>f.Rows[0].PendingVerification=true,
                f=>f.Rows[1].VerifiedActions=0,f=>f.Rows[1].OrderRows=2,f=>f.Rows[1].Observation=f.Rows[0].Observation,
                f=>f.Rows[1].Delivery=f.Rows[0].Delivery,f=>f.Rows[1].ArgumentsJson+=" ",
                f=>f.Source.Attempts=2,f=>f.Source.WireMatches=false,f=>f.Source.PhaseKind="WakeUp",
                f=>f.Source.TimestampUtc=f.Before.Meta.CapturedAtUtc,f=>f.Rows[0].TimestampUtc=f.After.Meta.CapturedAtUtc,
                f=>f.Source.ReturnedToolDigests![0]=new string('F',64),f=>f.Source.ReturnedToolDigests=["A","B","C"]
            })Reject(edit);
        });

        run("DelayedBattle281. No later or cross-seat replay, clipped results, displaced clock or altered menu",()=>
        {
            foreach(var edit in new Action<RouteCase281>[]{
                f=>f.Messages[^2].Content+="!",f=>f.Messages[^1].Content="!"+f.Messages[^1].Content,
                f=>f.Messages[^1].Content=f.Messages[^1].Content!.Replace(mount,"Changed",StringComparison.Ordinal),
                f=>f.Messages[^1].HostClock=null,f=>f.Messages[^3].ToolCalls![0].ArgumentsJson+=" ",
                f=>f.Messages[^3].ToolCalls!.Reverse(),f=>f.Messages[^1].ToolCallId="other",
                f=>f.Messages.Insert(0,f.Messages[^2]),f=>f.Messages.Add(new(){Content=added}),
                f=>f.Menu.ActiveToolNames.Clear(),f=>f.Menu.ExcludedToolsWithReason.Add("battle_command","closed"),
                f=>Fn(f.Menu)["parameters"]!["properties"]!["battleId"]!["enum"]=new JsonArray("5308"),
                f=>Fn(f.Menu)["parameters"]!["properties"]!["action"]!["enum"]=new JsonArray("retreat"),
                f=>Fn(f.Menu)["description"]=added
            })Reject(edit,true);
            foreach(int choice in new[]{0,1,2,3})
            {
                var f=Make();var cue=Observe(f,choice!=3);
                Assert(Take(f,cue,choice==0?1:2,choice==1?66:65,choice==2?14:13)==null &&
                    Take(f,cue)==null,"No retry after a failed check");
            }
        });

        run("DelayedBattle281. Schema reserve and full input preflight precede the only local description change",()=>
        {
            var f=Make();var candidate=Take(f,Observe(f))!;
            var xs=new LlmEndpointProfile{ProviderName="XS",Model="deepseek-v4.1-flash-1214",ReasoningEffort="max",
                RequireServedModelMatch=true,MaxOutputTokens=393216,Stream=false,ParallelToolCalls=true};
            string Wire(DynamicToolPaletteSnapshot menu)=>OpenAiStreamingClient.BuildChatCompletionsPayloadJson(
                xs,f.Messages,false,menu.OpenAiTools,"auto",true);
            var original=Wire(f.Menu);var next=Wire(candidate);
            var json=JsonNode.Parse(next)!;
            json["tools"]![0]!["function"]!["description"]="Existing";
            Assert(JsonNode.DeepEquals(json,JsonNode.Parse(original)) && !next.Contains(token,StringComparison.Ordinal) &&
                !added.Contains("3192") && !added.Contains("1758") && added.Length<=180,"Unexpected payload change");
            var budget=new PromptContextBudgetConfig{EqualBudgetResearchMode=true,ContextWindowTokens=1000000};
            var limits=new Session281.SessionBudgetResolution(PromptBudgetPolicy.HighCapacity1M70,393216,570000,"EqualBudgetResearch");
            var cost=Session281.MeasureSystemAndToolOverhead("Synthetic",candidate.OpenAiTools);
            int input=checked((int)RequestBudgetCheck.Measure(limits,1000000,xs,next)!.EstimatedInputTokens);
            void Probe(int reserve,int cap,bool allow)
            {
                budget.SystemAndToolSchemaReserveTokens=reserve;
                var selected=f.Menu;int chars=1,tokens=1;
                Session281.FitSeatMenu("Synthetic",budget,xs,limits with{EffectiveInputBudgetTokens=cap},
                    f.Messages,candidate,ref selected,ref chars,ref tokens);
                Assert(Wire(selected)==(allow?next:original) && Wire(f.Menu)==original,"Do not crowd out mandatory feedback");
            }
            Probe(cost.EstimatedSystemAndToolTokens-1,input,false);
            Probe(cost.EstimatedSystemAndToolTokens,input-1,false);
            Probe(cost.EstimatedSystemAndToolTokens,input,true);
        });
    }
}
