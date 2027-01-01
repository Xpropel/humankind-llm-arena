using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class SR36RouteLifetimeTests
{
    private static void Check(bool ok,string message)
    {
        if(!ok) throw new InvalidOperationException(message);
    }

    private sealed class Case : IDisposable
    {
        private readonly string root=Directory.CreateTempSubdirectory("sr36routes-").FullName;
        private readonly ArenaMatchConfig config;
        public MatchTelemetryRecorder Recorder { get; private set; }
        public string Log=>Path.Combine(Recorder.RunDirectory,"settlement_route_observations.jsonl");
        public string Audit=>Path.Combine(Recorder.RunDirectory,"action_audit.jsonl");
        public Case()
        {
            config=new ArenaMatchConfig { RunName="routes",RunsOutputDirectory=root,MaxTurns=12 };
            Recorder=new MatchTelemetryRecorder(config);
            Recorder.UpdateGameMetadata(new GameOverviewDto { GameId="game",LoadId="load",Turn=7,
                WorldWidth=10,WorldHeight=10,NumberOfMajorEmpires=4,PluginVersion=ArenaRelease.Current });
            Opening(7);
        }
        public void Dispose()=>Directory.Delete(root,true);

        public static EmpireCompleteHumanView View(int turn,int? destination=null) => new()
        {
            Meta=new() { GameId="game",LoadId="load",EmpireIndex=1,Turn=turn,SandboxFrame=turn*10,
                WorldWidth=10,WorldHeight=10,NumberOfMajorEmpires=4,IsAlive=true,BridgeVersion=ArenaRelease.Current },
            Military=new() { OwnArmies=[new() { ArmyGuid=7001,OwnerEmpireIndex=1,TileIndex=0,
                GoToDestinationTileIndex=destination,OwnCondition=new(){HasGoToAction=destination.HasValue} }] }
        };

        public EmpireCompleteHumanView Opening(int turn,int? destination=null,string? status=null)
        {
            var view=View(turn,destination);
            if(status!=null)view.Settlements.Add(new(){SettlementGuid=31,TileIndex=2,Status=status});
            var dir=Directory.CreateDirectory(Path.Combine(Recorder.RunDirectory,"operator_control")).FullName;
            var hash=PlayerControlAudit.HashViews(new Dictionary<int,EmpireCompleteHumanView>{{1,view}});
            File.WriteAllText(Path.Combine(dir,$"turn_{turn:D4}.json"),JsonSerializer.Serialize(new {
                Recorder.RunId,view.Meta.GameId,view.Meta.LoadId,Turn=turn,view.Meta.SandboxFrame,ArchiveSeatSha256=hash
            }));
            Recorder.RecordEmpireHumanView(turn,1,view);
            return view;
        }

        public void Order(string id,int turn=7,int tile=2,string kind="goto_and_settle",bool applied=false,int? frame=null)
        {
            string name=kind switch { "goto_and_settle"=>"OrderGoToAndSettle","move_army"=>"OrderGoTo",
                "cancel_army_movement"=>"OrderCancelArmyMovement","found_outpost"=>"OrderArmySettle",_=>throw new ArgumentException(kind) };
            var command=new GameActionCommandDto { ActionId=id,ActionType=kind,Parameters=new() { ["armyGuid"]="7001" } };
            if(kind!="cancel_army_movement")command.Parameters["tileIndex"]=tile.ToString();
            if(kind is "goto_and_settle" or "found_outpost")command.Parameters["convertIntoCity"]="false";
            var ticket=new GameActionResultDto { ActionId=id,ActionType=kind,OrderType=name,Succeeded=true,
                OrderResponse="Valid", PostOrderResponse="Valid",PostOrderResponseValue=1,ValidationFrame=frame??turn*10+1,
                OutcomeKind=applied?OrderOutcomeKind.Applied:OrderOutcomeKind.PendingOrUnverified };
            Recorder.RecordActionExecution(turn,1,1,new GameActionBatchRequest{Commands=[command]},
                new GameActionBatchResponse{Results=[ticket]},round:1,subPhaseIndex:1,phaseKind:"Interactive",
                toolCallId:"call-"+id,receiptId:"receipt-"+id);
        }

        public SettlementRoutes.Reading[] Read()=>File.ReadLines(Log)
            .Select(x=>JsonSerializer.Deserialize<SettlementRoutes.Reading>(x)!).ToArray();

        public void Resume()
        {
            var previous=File.ReadAllBytes(Audit);
            byte[]? history=File.Exists(Log)?File.ReadAllBytes(Log):null;
            Recorder=new MatchTelemetryRecorder(config,resumeRunDirectory:Recorder.RunDirectory);
            Check(File.ReadAllBytes(Audit).SequenceEqual(previous),"Recovery rewrote action history.");
            Check(history==null?!File.Exists(Log):File.ReadAllBytes(Log).SequenceEqual(history),"Recovery duplicated route observations.");
        }
    }

    private static void RegisterArrivalMenu(Action<string,Action> run)
    {
        var baseline=DateTimeOffset.UtcNow;
        var prior=new RequestBudgetCheck("EqualBudgetResearch",5000,500,10000,80,null,50,null);

        EmpireCompleteHumanView View(int turn,int frame,int observation,int tile,bool active=false,string? site=null)
        {
            var v=Case.View(turn,active?2:null);
            var m=v.Meta;
            m.BridgeVersion="0.6.20";m.IsReady=false;m.WorldSeed=null;m.EmpireGuid=55;
            m.SandboxFrame=frame;m.SeatObservationSequence=observation;
            m.CapturedAtUtc=baseline.AddDays(turn==7?-1:1).AddSeconds(observation);
            v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=1;
            var a=v.Military.OwnArmies.Single();
            a.TileIndex=a.Column=tile;a.Row=0;a.TerritoryIndex=3;
            a.State="Idle";a.IsAutoExplore=false;a.IsLocked=false;a.MovementSpeed=4;
            a.OwnCondition.OwnRosterVerified=true;a.OwnCondition.IsLockedByBattle=false;
            a.OwnCondition.CanFurtherGoToAction=active && tile!=2 && turn==8;
            a.GoToDestinationTurn=active?0:null;
            a.UnitsTotalCount=1;
            a.Units=[new(){UnitGuid=7102,DefinitionName="Scout",MovementRatio=1,MovementRatioExact=1}];
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[];
            for(int i=0;i<=2;i++)v.Map.ExploredHexTiles.Add(new(){TileIndex=i,Column=i,Row=0,TerritoryIndex=3,
                VisibilityState="LiveVisible",VisibleArmyGuid=i==tile?7001UL:0UL});
            v.Map.ExploredTerritories=[new(){TerritoryIndex=3,OwnerEmpireIndex=-1,Claimed=false,IsOwnedByCity=false}];
            if(site!=null)
            {
                v.Settlements.Add(new(){SettlementGuid=31,TileIndex=2,Column=2,Row=0,Status=site,CityFlags="None",
                    MainTerritoryIndex=3,FoundationTurn=8,OriginalEmpireIndex=1,Name="PrivateFixtureName"});
                var land=v.Map.ExploredTerritories[0];
                land.SettlementGuid=31;land.SettlementCenterTileIndex=2;land.SettlementStatus=site;
                land.OwnerEmpireIndex=1;land.Claimed=true;
                v.Map.ExploredHexTiles[2].VisibleDistrictGuid=92;
            }
            return v;
        }
        EmpireCompleteHumanView Open(Case c,string change="",bool automatic=false)
        {
            var cmd=new GameActionCommandDto { ActionId="march",ActionType="goto_and_settle",
                Parameters=new(){{"armyGuid","7001"},{"tileIndex","2"},{"convertIntoCity","false"},{"maxTurns","2"}} };
            var ticket=new GameActionResultDto { ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderType="OrderGoToAndSettle",
                Succeeded=true,PostOrderResponse="Valid",OrderResponse="Valid",PostOrderResponseValue=1,PathResultStatus="Success" };
            (ticket.OutcomeKind,ticket.VerificationMessage)=Tools.SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1,cmd,ticket,View(7,70,1,0),View(7,73,2,1,true));
            Check(ticket.OutcomeKind==OrderOutcomeKind.PendingOrUnverified &&
                ticket.VerificationMessage.StartsWith("[RouteCommittedInTransit] Army 7001",StringComparison.Ordinal),
                "The original route must have a real pending movement receipt.");
            switch(change)
            {
                case "path":ticket.PathResultStatus="Fail";break;
                case "receipt":ticket.VerificationMessage="Pending.";break;
                case "ticket":ticket.PostOrderResponseValue=2;break;
                case "command":ticket.OrderResponse="Invalid";break;
                case "city":cmd.Parameters["convertIntoCity"]="true";break;
                case "timeout":ticket.IsTimeout=true;break;
            }
            c.Recorder.RecordActionExecution(7,1,1,new GameActionBatchRequest { Commands=[cmd] },
                new GameActionBatchResponse { Results=[ticket] },round:1,subPhaseIndex:1,phaseKind:"Interactive",
                toolCallId:change=="crossed"?"different":cmd.ActionId,receiptId:Guid.NewGuid().ToString("N"));
            if(change=="ambiguous")c.Order("duplicate");
            var start=View(8,80,3,automatic?2:1,!automatic);
            c.Recorder.RecordEmpireHumanView(8,1,start);
            return start;
        }
        static DynamicToolPaletteSnapshot Panel()=>new(){ActiveToolNames=["view_panel"],
            OpenAiTools=[JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs["view_panel"].OpenAiDefinition)!.AsObject()]};
        static string Label(DynamicToolPaletteSnapshot? menu)=>menu==null?"":((JsonObject)menu.OpenAiTools[0])
            ["function"]!["description"]!.GetValue<string>();

        // Use the production payload estimator. A one-token deficit must leave
        // the source references, schema accounting and subsequent hint intact.
        static bool Fit(DynamicToolPaletteSnapshot original,DynamicToolPaletteSnapshot marked,
            SettlementArrivalMenu.Proposal? proposal,int reserveDelta=0,int inputDelta=0)
        {
            const string system="Synthetic";
            List<LlmChatMessage> history=[new(){Role="system",Content=system},new(){Role="user",Content="Review my options."}];
            var profile=new LlmEndpointProfile{ProviderName="QA",Model="synthetic-budget-profile",ReasoningEffort="max",
                RequireServedModelMatch=true,MaxOutputTokens=393216,Stream=false,ParallelToolCalls=true};
            var limits=new EmpireTurnToolSession.SessionBudgetResolution(PromptBudgetPolicy.HighCapacity1M70,393216,570784,"EqualBudgetResearch");
            var cost=EmpireTurnToolSession.MeasureSystemAndToolOverhead(system,marked.OpenAiTools);
            var wire=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,history,false,marked.OpenAiTools,"auto",true);
            int cap=checked((int)RequestBudgetCheck.Measure(limits,1000000,profile,wire)!.EstimatedInputTokens);
            var budget=new PromptContextBudgetConfig{EqualBudgetResearchMode=true,ContextWindowTokens=1000000,
                SystemAndToolSchemaReserveTokens=cost.EstimatedSystemAndToolTokens+reserveDelta};
            var selected=original;int size=7,tokens=9;
            EmpireTurnToolSession.FitProposedMenu(system,budget,profile,limits with{EffectiveInputBudgetTokens=cap+inputDelta},
                history,marked,proposal,ref selected,ref size,ref tokens);
            bool accepted=ReferenceEquals(selected,marked);
            Check(accepted ? size==cost.ToolSchemaChars && tokens==cost.EstimatedSystemAndToolTokens :
                ReferenceEquals(selected,original) && size==7 && tokens==9,"Selection changed the wrong menu or accounting.");
            return accepted;
        }
        string Accepted(SettlementArrivalMenu cue,Case trial,DynamicToolPaletteSnapshot menu,
            EmpireCompleteHumanView start,EmpireCompleteHumanView current,int round)
        {
            var marked=cue.For(trial.Recorder,menu,start,current,1,8,round,prior,out var proposal);
            if(marked==null)return "";
            Check(proposal!=null && Fit(menu,marked,proposal),"The exact menu budget must accept its proposal.");
            return Label(marked);
        }

        foreach(bool schema in new[]{true,false})
        run("R298.CampBudget. Retry an unselected "+(schema?"position notice after schema rejection":"camp notice after wire rejection"),()=>
        {
            using var c=new Case();
            var cue=new SettlementArrivalMenu();var start=Open(c);var menu=Panel();string original=Label(menu);
            var arrived=View(8,87,5,2);
            if(!schema)Check(Accepted(cue,c,menu,start,arrived,4).Contains("Founding unconfirmed."),"Missing arrival.");
            var current=schema?arrived:View(8,87,6,2,site:"Camp");
            var marked=cue.For(c.Recorder,menu,start,current,1,8,5,prior,out var pending);
            Check(marked!=null && pending!=null && !Fit(menu,marked,pending,schema?-1:0,schema?0:-1),
                "The marker exceeded a hard budget.");
            var next=View(8,87,7,2,site:schema?null:"Camp");
            string retry=Accepted(cue,c,menu,start,next,6);
            Check(retry.Contains("Outpost check T8 F87 O7:") &&
                retry.Contains(schema?"GoTo inactive. Founding unconfirmed.":"Own Camp, cityId=31. Cause unknown.") &&
                Accepted(cue,c,menu,start,next,7)=="" && Label(menu)==original,
                "A dropped hint consumed a stage or a selected one was repeated.");
            if(schema)Check(Accepted(cue,c,menu,start,View(8,88,8,2),8)=="","Repeated the same stage on a later observation.");
        });
        run("R298.CampBudget. Only the exact accepted proposal advances the session clock",()=>
        {
            using var c=new Case();
            var start=Open(c);var menu=Panel();var cue=new SettlementArrivalMenu();
            var arrival=View(8,87,5,2);
            var first=cue.For(c.Recorder,menu,start,arrival,1,8,4,prior,out var a)!;
            var parallel=new SettlementArrivalMenu();
            var second=parallel.For(c.Recorder,menu,start,arrival,1,8,4,prior,out var b)!;
            Check(a!=null && b!=null && Label(first)==Label(second) &&
                !Fit(Panel(),first,a) && !Fit(menu,second,a),"A matching description cannot stand in for the selected menu.");
            Check(Fit(menu,second,b) && Fit(menu,first,a) && !Fit(menu,first,a),"Independent sessions shared a stage.");
            var later=View(8,87,6,2,site:"BeingSettled");
            var progress=cue.For(c.Recorder,menu,start,later,1,8,5,prior,out var p)!;
            Check(!Fit(menu,progress,p,inputDelta:-1) && Accepted(cue,c,menu,start,later,6).Contains("Own BeingSettled"),
                "A dropped offer consumed the exact observation.");
        });
        run("R298.CampBudget. Drop a superseded proposal and preserve unrelated selections",()=>
        {
            using var c=new Case();
            var start=Open(c);var menu=Panel();var cue=new SettlementArrivalMenu();
            var first=cue.For(c.Recorder,menu,start,View(8,86,4,2),1,8,4,prior,out var pending)!;
            Check(!Fit(menu,Panel(),null,inputDelta:-1) && Fit(menu,Panel(),null),"The ordinary budget contract changed.");
            Check(Accepted(cue,c,menu,start,View(8,87,5,2,site:"BeingSettled"),5).Contains("Own BeingSettled") &&
                !Fit(menu,first,pending) && Accepted(cue,c,menu,start,View(8,87,6,2,site:"Camp"),6).Contains("Own Camp"),
                "An obsolete proposal reversed progress or displaced the selected menu.");
        });

        run("R295.CampDecision. Continue movement, then verify the site on the same frame at a later seat observation",()=>
        {
            using var c=new Case();
            var start=Open(c);
            var input=View(8,83,4,1,true);
            var arrival=View(8,87,5,2);
            arrival.LateWarTelemetry=new() { ViewerEmpireIndex=1,OwnSettlementSurveillance=[new(){SettlementGuid=31}] };
            var cmd=new GameActionCommandDto {ActionId="resume",ActionType="further_actions",
                Parameters=new(){{"armyIds","7001"},{"origins","1"}}};
            var r=new GameActionResultDto { ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderType="OrderFurtherActions",
                Succeeded=true,PostOrderResponse="Valid",OrderResponse="Valid",PostOrderResponseValue=1 };
            var read=Tools.SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,r,input,arrival);
            Check(read.Outcome==OrderOutcomeKind.Applied && read.Feedback.Contains("At destination, route ended.") &&
                !read.Feedback.Contains("Camp"),"Continuation credit must stay limited to the route.");
            r.OutcomeKind=read.Outcome;r.VerificationMessage=read.Feedback;
            c.Recorder.RecordActionExecution(8,3,1,new GameActionBatchRequest { Commands=[cmd] },
                new GameActionBatchResponse { Results=[r] },round:3,subPhaseIndex:1,phaseKind:"Interactive",
                toolCallId:cmd.ActionId,receiptId:Guid.NewGuid().ToString("N"));
            var history=File.ReadAllBytes(c.Audit);var observations=File.ReadAllBytes(c.Log);
            var cue=new SettlementArrivalMenu();
            var menu=Panel();string original=Label(menu);
            string Show(EmpireCompleteHumanView v,int round)=>Accepted(cue,c,menu,start,v,round);
            Check(Show(arrival,4)==original+" Outpost check T8 F87 O5: army 7001 at (2,0). GoTo inactive. Founding unconfirmed. "+
                "Recheck view_panel(tab=\"cities\",targetId=\"outposts\") before any site order.",
                "The auxiliary index cannot confirm settlement. Position must not invite automatic retries.");
            var visible=View(8,87,6,2,site:"Camp");
            var badTime=View(8,87,6,2,site:"Camp");
            badTime.Meta.CapturedAtUtc=arrival.Meta.CapturedAtUtc;
            Check(Show(arrival,4)=="" && Show(View(8,87,5,2,site:"Camp"),5)=="" && Show(badTime,5)=="" &&
                Show(visible,5)==original+" Outpost check T8 F87 O6: army 7001 at (2,0). Own Camp, cityId=31. Cause unknown. Do not repeat found_outpost." &&
                Show(visible,6)=="" && Label(menu)==original,"Reuse, private name, wrong time or attributed result.");
            Check(File.ReadAllBytes(c.Audit).SequenceEqual(history) && File.ReadAllBytes(c.Log).SequenceEqual(observations) &&
                c.Read() is [{State:"InTransit"}] && r.VerificationMessage==read.Feedback,
                "A decision hint must not append an order or revise a receipt or opening.");
        });
        run("R295.CampDecision. A live order at the destination, an automatic arrival and construction are distinct",()=>
        {
            using var c=new Case();
            var start=Open(c);
            var cue=new SettlementArrivalMenu();
            string Show(EmpireCompleteHumanView v)=>Accepted(cue,c,Panel(),start,v,3);
            Check(Show(View(8,84,4,2,true)).Contains("GoTo active. Do not repeat found_outpost.") &&
                Show(View(8,85,5,2,site:"BeingSettled")).Contains("Own BeingSettled (in progress)") &&
                Show(View(8,86,6,2))=="" && Show(View(8,87,7,2,site:"Camp")).Contains("Own Camp, cityId=31."),
                "An unfinished site must not imply a completed foundation or prompt another order.");
            using var other=new Case();
            var arrived=Open(other,automatic:true);
            Check(Label(new SettlementArrivalMenu().For(other.Recorder,Panel(),arrived,arrived,1,8,1,null))
                .Contains("GoTo inactive. Founding unconfirmed."),"Opening arrival incorrectly required a prior response.");
        });
        run("R295.CampDecision. Suppress ambiguous, stale, hidden and unrelated readings",()=>
        {
            using var c=new Case();
            var start=Open(c);
            foreach(Action<EmpireCompleteHumanView> edit in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.GameId="other",v=>v.Meta.LoadId="new",v=>v.Meta.Turn++,v=>v.Meta.EmpireIndex++,
                v=>v.Meta.EmpireGuid++,v=>v.Meta.IsReady=true,v=>v.Meta.IsAlive=false,v=>v.Meta.WorldSeed=7,
                v=>v.Meta.SeatObservationSequence=3,v=>v.Meta.CapturedAtUtc=start.Meta.CapturedAtUtc,
                v=>v.Meta.SandboxFrame=80,v=>v.UnavailableSections.Add("Settlements"),
                v=>v.Military.OwnArmies[0].GoToDestinationTileIndex=1,v=>v.Military.OwnArmies[0].GoToDestinationTurn=2,
                v=>v.Military.OwnArmies[0].OwnCondition.HasGoToAction=null,v=>v.Military.OwnArmies[0].OwnerEmpireIndex++,
                v=>v.Military.OwnArmies[0].Units[0].UnitGuid++,v=>v.Military.OwnArmies[0].OwnCondition.OwnRosterVerified=false,
                v=>v.Military.OwnArmies[0].IsLocked=true,v=>v.Military.OwnArmies[0].IsRetreating=true,
                v=>v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged",v=>v.Map.ExploredHexTiles[2].VisibleArmyGuid=0,
                v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[2]),v=>v.Map.ExploredTerritories[0].Claimed=true,
                v=>v.Settlements.Add(new(){SettlementGuid=71,TileIndex=3,Name="outposts"})})
            {
                var v=View(8,85,4,2);edit(v);
                Check(new SettlementArrivalMenu().For(c.Recorder,Panel(),start,v,1,8,2,prior)==null,"Unbound arrival.");
            }
            foreach(Action<EmpireCompleteHumanView> edit in new Action<EmpireCompleteHumanView>[]{
                v=>v.Settlements[0].FoundationTurn=7,v=>v.Map.ExploredTerritories[0].SettlementGuid++,
                v=>v.Map.ExploredTerritories[0].OwnerEmpireIndex=2,v=>v.Map.ExploredHexTiles[2].VisibleDistrictGuid=null,
                v=>v.Settlements.Add(v.Settlements[0]),v=>v.Settlements[0].Status="City"})
            {
                var v=View(8,85,4,2,site:"Camp");edit(v);
                Check(new SettlementArrivalMenu().For(c.Recorder,Panel(),start,v,1,8,2,prior)==null,"Unbound camp.");
            }
            var ok=View(8,85,4,2);var broken=Panel();broken.ActiveToolNames.Clear();
            var check=new SettlementArrivalMenu();
            Check(check.For(c.Recorder,Panel(),start,ok,1,8,2,prior with {PostflightViolation="limit"})==null &&
                check.For(c.Recorder,broken,start,ok,1,8,2,prior)==null &&
                check.For(c.Recorder,Panel(),start,ok,1,8,2,prior)!=null,"Budget, schema or control failure.");
        });
        run("R295.CampDecision. A later independent order at the same site does not complete the old receipt",()=>
        {
            using var c=new Case();
            var start=Open(c);
            c.Order("separate",turn:8,kind:"found_outpost",applied:true);
            var menu=new SettlementArrivalMenu();
            var current=View(8,91,8,2,site:"Camp");
            string description=Label(menu.For(c.Recorder,Panel(),start,current,1,8,3,prior));
            var audit=File.ReadAllLines(c.Audit).Select(line=>JsonSerializer.Deserialize<ActionAuditLine>(line)).ToArray();
            Check(description.Contains("Own Camp, cityId=31. Cause unknown.") && !description.Contains("Founded") &&
                audit is [{ActionType:"goto_and_settle",Outcome:OrderAudit.Pending},{ActionType:"found_outpost",Outcome:OrderAudit.Applied}],
                "The new site cannot assign credit to an earlier route.");
        });
        run("R295.CampDecision. Refused or unmatched previous orders never supply the new advice",()=>
        {
            foreach(string change in new[]{"path","receipt","ticket","command","city","timeout","crossed","ambiguous"})
            {
                using var c=new Case();var start=Open(c,change);
                Check(new SettlementArrivalMenu().For(c.Recorder,Panel(),start,View(8,86,4,2),1,8,2,prior)==null,change);
            }
        });
    }

    public static void Register(Action<string,Action> run)
    {
        RegisterArrivalMenu(run);
        AttachedSite300Tests.Register(run);
        LiveFeedback301Tests.Register(run);
        LiveFeedback302Tests.Register(run);
        LiveFeedback303Tests.Register(run);
        LiveFeedback304Tests.Register(run);
        LiveFeedback305Tests.Register(run);
        LiveFeedback306Tests.Register(run);
        ArchitectureUnitTests.RegisterTrade307(run);
        run("SR36 T96 direct outpost at a different tile retires the earlier march through resume",()=>
        {
            using var c=new Case();
            c.Order("travel");
            c.Opening(8,2);
            c.Order("built-elsewhere",turn:8,tile:3,kind:"found_outpost",applied:true);
            var e=c.Read();
            var audit=File.ReadLines(c.Audit).Select(x=>JsonSerializer.Deserialize<ActionAuditLine>(x)!).ToArray();
            Check(e is [{State:"InTransit"},{State:"Superseded",CauseAction:"built-elsewhere",CurrentTile:3}] &&
                e[1].Order.Target==2 && e[1].Order.Hash==audit[0].Hash && e[1].CauseHash==audit[1].Hash &&
                audit[0].Outcome==OrderAudit.Pending,"An alternate site left a stale route or credited the original target.");
            c.Resume();
            var v=c.Opening(9,2);
            var msg=c.Recorder.SettlementProgress(v,1,9);
            Check(msg.Contains("Superseded") && msg.Contains("requested an outpost at (3,0)") && !msg.Contains("InTransit") &&
                c.Read().Length==2 && c.Recorder.SettlementProgress(v,0,9)=="","Recovered route or viewer was wrong.");
        });
        run("SR36 only an applied, bound, different outpost closes a previous march without frame data",()=>
        {
            foreach(var variant in new[]{"applied","same-target","same-turn","invalid-tile","other-seat","other-load",
                                         "other-army","rejected","incomplete","timeout","city","wrong-type","flagged"})
            {
                var routes=new SettlementRoutes();
                var a=new ActionAuditLine{Turn=94,EmpireIndex=1,ActionId="original",ActionType="goto_and_settle",OrderType="OrderGoToAndSettle",
                    Outcome=OrderAudit.Pending,Succeeded=true,PostOrderResponse="Valid",PostOrderResponseValue=1,Hash=new string('a',64),
                    Parameters=new(){{"armyGuid","1861"},{"tileIndex","1895"},{"convertIntoCity","false"}}};
                routes.Accept(a,"game","load");
                var b=new ActionAuditLine{Turn=variant=="same-turn"?94:96,EmpireIndex=variant=="other-seat"?2:1,ActionId="direct",
                    ActionType=variant=="wrong-type"?"move_army":"found_outpost",OrderType="OrderArmySettle",
                    Outcome=variant=="rejected"?OrderAudit.Pending:OrderAudit.Applied,Succeeded=true,OrderResponse="Valid",
                    PostOrderResponse="Valid",PostOrderResponseValue=variant=="incomplete"?null:1,Hash=new string('b',64),
                    IsTimeout=variant=="timeout",FailureCode=variant=="flagged"?"Refused":null,
                    Parameters=new(){{"armyGuid",variant=="other-army"?"3625":"1861"},
                        {"tileIndex",variant=="same-target"?"1895":variant=="invalid-tile"?"-1":"1818"},
                        {"convertIntoCity",variant=="city"?"true":"false"}}};
                var rows=routes.Accept(b,"game",variant=="other-load"?"other":"load");
                Check(variant=="applied" ? rows is [{State:"Superseded",CurrentTile:1818}] && routes.ObservedSeats(97).Length==0 :
                    rows.Count==0 && routes.ObservedSeats(97).Length==1,"Order evidence scope failed for "+variant);
            }
        });
        run("SR36 route cancellation persists immediately and reaches only the next matching opening",()=>
        {
            using var c=new Case();
            c.Order("pending");
            c.Order("cancel",kind:"cancel_army_movement",applied:true,frame:72);
            var events=c.Read();
            var hashes=File.ReadLines(c.Audit).Select(x=>JsonSerializer.Deserialize<ActionAuditLine>(x)!).ToArray();
            Check(events is [{State:"Cancelled",CauseAction:"cancel"}] && events[0].Order.Hash==hashes[0].Hash &&
                events[0].CauseHash==hashes[1].Hash && hashes[0].Outcome==OrderAudit.Pending,
                "Cancellation must bind both the original and deciding tickets.");
            c.Resume();
            var next=c.Opening(8,2);
            string Progress()=>c.Recorder.SettlementProgress(next,1,8);
            Check(Progress().Contains("Cancelled") && !Progress().Contains("InTransit") &&
                c.Recorder.SettlementProgress(next,0,8)=="","Cancellation disappeared or crossed seats.");
            next.Meta.LoadId="reload";
            Check(Progress()=="","Cancellation crossed a load.");
            Check(c.Recorder.SettlementProgress(c.Opening(9,2),1,9)=="" && c.Read().Length==1,"Repeated a terminal event.");
        });
        run("SR36 route pending requests retain separate identities and applied movement supersedes only open routes",()=>
        {
            using var c=new Case();
            c.Order("route-a");
            c.Order("route-b",tile:3,frame:72);
            c.Order("uncertain-cancel",kind:"cancel_army_movement",frame:73);
            Check(!File.Exists(c.Log),"Pending tickets cannot certify another route's cancellation.");
            c.Opening(8,3);
            var events=c.Read();
            Check(events.Length==2 && events.Single(x=>x.Order.Action=="route-a").State=="RouteChanged" &&
                events.Single(x=>x.Order.Action=="route-b").State=="InTransit","Pending route overwritten.");
            c.Order("new-route",8,4,"move_army",true);
            Check(c.Read().Last() is {State:"Superseded",CauseAction:"new-route",Order.Action:"route-b"},
                "Applied move failed to close its predecessor.");
            c.Resume();
            var v=c.Opening(9,2);
            Check(c.Recorder.SettlementProgress(v,1,9).Contains("Superseded") && c.Read().Length==3,
                "Changed route revived on restart.");
        });
        run("SR36 route recovery replays verified openings and preserves unknown and unfinished sites",()=>
        {
            using var c=new Case();
            c.Order("route");
            c.Opening(8);
            c.Resume();
            c.Opening(9,status:"BeingSettled");
            c.Resume();
            c.Opening(10,status:"Camp");
            c.Resume();
            c.Resume();
            c.Opening(11,2);
            Check(c.Read().Select(x=>x.State).SequenceEqual(["Unknown","SettlementStarted","SiteObserved"]),
                "An uncertain observation closed a route or an observed site reopened.");
        });
        run("SR36 route recovery rejects archived player data inconsistent with operator evidence",()=>
        {
            using var c=new Case();
            c.Order("route");
            c.Opening(8,2);
            var path=Path.Combine(c.Recorder.RunDirectory,"turns","turn_0008","empire_1","human_view.json.gz");
            MatchTelemetryRecorder.WriteGzipJson(path,Case.View(8,3));
            bool rejected=false;
            try { c.Resume(); }
            catch (InvalidDataException ex) { rejected=ex.Message.Contains("archived player opening"); }
            Check(rejected,"Stale or replaced player archive passed the opening hash check.");
        });
        run("SR36 untrusted route labels cannot certify settlement and stale actions cannot cancel a newer request",()=>
        {
            using var c=new Case();
            c.Order("route",frame:74);
            c.Order("stale",kind:"cancel_army_movement",applied:true,frame:72);
            Check(!File.Exists(c.Log),"Earlier validation frame closed a later route.");
            c.Opening(8,2);
            var fake=c.Read().Single() with { State="SiteObserved" };
            File.WriteAllText(c.Log,JsonSerializer.Serialize(fake)+Environment.NewLine);
            c.Resume();
            c.Opening(9,2);
            Check(c.Read().Last() is {Turn:9,State:"InTransit"},"Trusted an unverified settlement claim.");
        });
    }
}
