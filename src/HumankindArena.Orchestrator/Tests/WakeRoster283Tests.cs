using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using Session=HumankindArena.Orchestrator.EmpireTurnToolSession;

namespace HumankindArena.Orchestrator;

internal static partial class WakeUpBattleAck20Tests
{
    private static void RunRoster283(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Page(bool initial=false,int count=1)
        {
            var v=BuildView(frame:initial?20:25,withBattlePin:!initial);
            v.Meta.EmpireGuid=111;
            v.Meta.SeatObservationSequence=initial?40:43;
            v.UnavailableSections=[];
            v.Map.ExploredHexTiles.Clear();
            for(int i=count-1;i>=0;i--){
                ulong id=(ulong)(41+i);
                v.Military.OwnArmies.Add(new(){OwnerEmpireIndex=1,ArmyGuid=id,TileIndex=12+i,Column=2+i,Row=1,
                    State="Idle",IsAutoExplore=false,IsLocked=false,IsRetreating=true,MovementSpeed=2,UnitsTotalCount=1,
                    OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false,HasGoToAction=false,CanFurtherGoToAction=false},
                    Units=[new(){UnitGuid=id+100,DefinitionName="Scout",HealthRatio=1,MovementRatio=0,MovementRatioExact=0m}]});
                v.Map.ExploredHexTiles.Add(new(){TileIndex=12+i,Column=2+i,Row=1,VisibleArmyGuid=id,VisibilityState="LiveVisible"});
            }
            v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=count;
            return v;
        }
        static DynamicToolPaletteSnapshot Menu(EmpireCompleteHumanView v)=>
            Session.PlayerPalette(v,new HashSet<string>(),manual:true,replies:true);
        static DynamicToolPaletteSnapshot? Read(DynamicToolPaletteSnapshot menu,EmpireCompleteHumanView v)=>
            WakeRosterMenu.For(menu,Page(true),v,1,39,2,3,8);
        static JsonObject Fn(DynamicToolPaletteSnapshot menu,string name="view_panel")=>
            ((JsonObject)menu.OpenAiTools[menu.ActiveToolNames.IndexOf(name)])["function"]!.AsObject();
        static string Text(DynamicToolPaletteSnapshot menu)=>Fn(menu)["description"]!.GetValue<string>();

        const string start=" Own roster T39 E1 F25 O43 | ";
        const string end=" | Retreating=true, MovementRatio=0, GoTo off. No route to resume. Strategic orders are closed for this reply.";
        run("R283 reply roster uses two currently visible flags without assigning a battle or a destination",()=>{
            var v=Page(count:2);var menu=Menu(v);
            Assert(Session.ShouldOfferPostResolutionBattlePinRound(v,new HashSet<int>(),false,false) &&
                !Session.ShouldOfferPostResolutionBattlePinRound(v,new HashSet<int>(),true,false) &&
                !menu.ActiveToolNames.Contains("army_upkeep") && !menu.ActiveToolNames.Contains("move_army"),"Wrong reply phase");
            string prior=Text(menu);
            var shown=Read(menu,v)!;
            Assert(Text(shown)==prior+start+"armyId=41 (2,1), armyId=42 (3,1)"+end &&
                Text(menu)==prior && Text(Menu(v))==prior && Read(shown,v)==null,"Current rows changed a shared tool or duplicated");
            v.Map.ExploredHexTiles[0].VisibleArmyGuid=0;
            Assert(Text(Read(menu,v)!)==prior+start+"armyId=41 (2,1)"+end,"A missing marker qualified another ID");
            v.Military.OwnArmies[1].OwnCondition.HasGoToAction=true;
            Assert(Read(menu,v)==null,"A different army's off flag applied to a live route");
        });

        run("R283 clock, menu and notification belong only to this reply",()=>{
            var v=Page();var menu=Menu(v);
            void Skip(EmpireCompleteHumanView a,int e=1,int t=39,int phase=2,int r=3)=>
                Assert(WakeRosterMenu.For(menu,a,v,e,t,phase,r,8)==null,"Wrong reply scope");
            Skip(Page(true),e:2);Skip(Page(true),t:40);Skip(Page(true),phase:1);Skip(Page(true),r:1);Skip(Page(true),r:8);
            foreach(var mutate in new Action<EmpireCompleteHumanView>[]{
                a=>a.Meta.LoadId="fresh",a=>a.Meta.GameId="other",a=>a.Meta.EmpireGuid++,
                a=>a.Meta.SandboxFrame=25,a=>a.Meta.SeatObservationSequence=43,a=>a.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc,
                a=>a.Meta.WorldWrap=!a.Meta.WorldWrap,a=>a.Meta.BridgeVersion="0.6.19",a=>a.UnavailableSections.Add("partial")})
            {var a=Page(true);mutate(a);Skip(a);}
            var old=Page();old.Meta.SandboxFrame=21;old.Meta.SeatObservationSequence=41;
            old.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(21);Skip(old);
            foreach(var edit in new Action<DynamicToolPaletteSnapshot>[]{
                m=>m.ExcludedToolsWithReason["view_panel"]="gone",m=>m.ActiveToolNames.Clear(),
                m=>Fn(m)["description"]="changed",m=>Fn(m)["parameters"]!["properties"]!["tab"]!["enum"]=new JsonArray("notes"),
                m=>Fn(m,"acknowledge_report")["parameters"]!["properties"]!["reportId"]!["enum"]=new JsonArray(BattlePinKey2),
                m=>{m.ActiveToolNames.Add("move_army");m.OpenAiTools.Add(TurnToolCatalog.AllSpecs["move_army"].OpenAiDefinition);}})
            {var changed=Menu(v);edit(changed);Assert(Read(changed,v)==null,"Wrong menu identity");}
            Assert(Read(menu,Page(count:5))==null,"Truncated a roster");
        });

        run("R283 unknown, ambiguous, foreign and moving rows stay silent",()=>{
            var menu=Menu(Page());
            Action<EmpireCompleteHumanView,ArmyCompleteState>[] edits=[
                (v,a)=>v.Meta.IsReady=true,(v,a)=>v.Meta.IsAlive=false,(v,a)=>v.UnavailableSections.Add("Domain9.Military"),
                (v,a)=>v.EventsAndNotifications.RecentNotifications[0].ViewerEmpireIndex=2,
                (v,a)=>v.Military.ReportAcknowledgements.Clear(),(v,a)=>v.Military.ActiveBattles.Add(new()),
                (v,a)=>a.IsAutoExplore=true,(v,a)=>a.IsLocked=true,(v,a)=>a.IsRetreating=false,
                (v,a)=>a.State="Moving",(v,a)=>a.ViewerBattleSlot=0,(v,a)=>a.NativeBattleIndex=0,
                (v,a)=>a.GoToDestinationTileIndex=13,(v,a)=>a.GoToDestinationTurn=0,(v,a)=>a.OwnerEmpireIndex=0,
                (v,a)=>a.OwnCondition.IsLockedByBattle=true,(v,a)=>a.OwnCondition.OwnRosterVerified=null,
                (v,a)=>a.OwnCondition.HasGoToAction=true,(v,a)=>a.OwnCondition.HasGoToAction=null,
                (v,a)=>a.OwnCondition.CanFurtherGoToAction=null,(v,a)=>a.OwnCondition.CanFurtherGoToAction=true,
                (v,a)=>a.UnitsTotalCount++,(v,a)=>a.Units[0].MovementRatioExact=null,(v,a)=>a.Units[0].MovementRatio=1,
                (v,a)=>a.Units[0].UnitGuid=null,(v,a)=>a.Units[0].UnitGuid=41,(v,a)=>a.Column++,
                (v,a)=>v.Military.OwnArmyCount++,(v,a)=>v.Military.OwnArmiesTotalCount++,(v,a)=>v.Map.HexTilesIncluded=false,
                (v,a)=>v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged",(v,a)=>v.Map.ExploredHexTiles[0].VisibleArmyGuid=0,
                (v,a)=>v.Map.ExploredHexTiles.Add(new(){TileIndex=13,Column=3,Row=1,VisibleArmyGuid=41,VisibilityState="LiveVisible"}),
                (v,a)=>v.Military.VisibleForeignArmies.Add(new(){TileIndex=12}),
                (v,a)=>v.Military.OwnSquadrons.Add(new(){OwnerEmpireIndex=1,SquadronGuid=77,UnitCount=1,Units=[a.Units[0]]})];
            for(int i=0;i<edits.Length;i++){var v=Page();edits[i](v,v.Military.OwnArmies[0]);Assert(Read(menu,v)==null,"Roster mutation "+i);}
        });

        foreach(bool paired in new[]{false,true})
        run("R283 actual menu serialization, exact reserve and preflight boundaries"+(paired?" with optional pin review":""),()=>{
            var v=Page();var source=Menu(v);var menu=source;
            if(paired)
                Assert(Session.MarkPinReview(ref menu,v,1,39,3,3,true),"Optional review missing from this reply");
            var marked=Read(menu,v)!;
            var xs=new LlmEndpointProfile{ProviderName="XS",Model="deepseek-v4.1-flash-1214",ReasoningEffort="max",
                RequireServedModelMatch=true,MaxOutputTokens=393216,Stream=false,ParallelToolCalls=true};
            List<LlmChatMessage> messages=[new(){Role="system",Content="Synthetic"},new(){Role="user",Content="Test"}];
            string Wire(DynamicToolPaletteSnapshot p)=>OpenAiStreamingClient.BuildChatCompletionsPayloadJson(
                xs,messages,false,p.OpenAiTools,"auto",true);
            string prior=Wire(menu),next=Wire(marked);
            var node=JsonNode.Parse(next)!;
            node["tools"]![menu.ActiveToolNames.IndexOf("view_panel")]!["function"]!["description"]=Text(menu);
            Assert(Text(marked)==Text(menu)+start+"armyId=41 (2,1)"+end && JsonNode.DeepEquals(node,JsonNode.Parse(prior)),
                "Anything beyond the one optional description changed");
            if(paired)
            {
                var later=Menu(v);
                Assert(prior.Contains("Reply count is a cap.") && Wire(Menu(v))==Wire(source) &&
                    !Wire(source).Contains("Reply count is a cap.") && next.Contains("Reply count is a cap.") &&
                    ExtractReportIdEnum(marked).SequenceEqual(new[]{BattlePinKey}) &&
                    !Session.MarkPinReview(ref later,v,1,39,4,3,true) && Wire(later)==Wire(source),"The pin changed identity or leaked across replies");
                var newView=Page();
                newView.Meta.SandboxFrame++; newView.Meta.SeatObservationSequence=44;
                newView.Meta.CapturedAtUtc=newView.Meta.CapturedAtUtc.AddSeconds(1);
                newView.Map.ExploredHexTiles[0].VisibleArmyGuid=0;
                Assert(Read(menu,newView)==null && Wire(menu)==prior,"A stale eligible roster replaced the newer missing marker");
            }
            var limits=new Session.SessionBudgetResolution(PromptBudgetPolicy.HighCapacity1M70,393216,570784,"EqualBudgetResearch");
            var cost=Session.MeasureSystemAndToolOverhead("Synthetic",marked.OpenAiTools);
            int input=checked((int)RequestBudgetCheck.Measure(limits,1000000,xs,next)!.EstimatedInputTokens);
            void Probe(int reserve,int cap,bool allow){
                var p=new PromptContextBudgetConfig{EqualBudgetResearchMode=true,ContextWindowTokens=1000000,
                    SystemAndToolSchemaReserveTokens=reserve};
                var actual=menu;int chars=0,tokens=0;
                Session.FitSeatMenu("Synthetic",p,xs,limits with{EffectiveInputBudgetTokens=cap},messages,marked,ref actual,ref chars,ref tokens);
                Assert(Wire(actual)==(allow?next:prior) && Wire(menu)==prior,"Exceeded either budget or mutated the next request");
            }
            Probe(cost.EstimatedSystemAndToolTokens-1,input,false);
            Probe(cost.EstimatedSystemAndToolTokens,input-1,false);
            Probe(cost.EstimatedSystemAndToolTokens,input,true);
        });
    }
}
