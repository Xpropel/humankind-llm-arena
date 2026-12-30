using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunLiveOrderIntentTests(Action<string,Action> Run)
    {
        RunSettlementSite19Tests(Run);
        RunSettlementBattle296Tests(Run);
        RunCampRouteSelection296Tests(Run);
        RunCampStride296Tests(Run);
        RunArmyOrderBrief297Tests(Run);
        static GameActionCommandDto? Choose(EmpireCompleteHumanView v,string action,params string[] kv)
        {
            var args=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<kv.Length;i+=2)args.Add(kv[i],kv[i+1]);
            return SimulationOrderToolHandler.TranslateToBridgeCommand("choice",action,args,v).Cmd;
        }
        static bool Rejected(Action check)
        {
            try { check(); return false; }
            catch (PlayerInputError) { return true; }
        }
        Run("BridgeIntent289 attack target aliases must agree without rewriting the selection",()=>
        {
            var p=StrictInput.Parameters(new Dictionary<string,string>
                {["attackerArmyGuid"]="17",["targetGuid"]="83",["useInstantResolve"]="false"});
            int? Tile(int? declared)=>StrictInput.AttackTile(p,StrictInput.Guid(StrictInput.Text(p,"targetGuid"),"targetGuid"),declared);
            Assert(Tile(null)==null && Tile(0)==0,"A target tile was invented or lost.");
            p["TargetArmyGuid"]="00083";p["targetTileIndex"]="4";
            var prior=p.ToArray();
            Assert(Tile(null)==4 && Tile(4)==4 && p.SequenceEqual(prior),"Matching legacy selections changed.");
            Assert(Rejected(()=>Tile(5)),"Conflicting coordinate and legacy tile accepted.");
            foreach(string token in new[]{"84","0","83,84","18446744073709551616"})
            {
                p["targetArmyGuid"]=token;
                Assert(Rejected(()=>Tile(4)) && p["targetGuid"]=="83" && p["targetArmyGuid"]==token,
                    "The supplied defender was ignored or replaced.");
            }
            p["targetArmyGuid"]="83";p["targetTileIndex"]="-1";
            Assert(Rejected(()=>Tile(null)),"An invalid explicit target tile was dropped.");
            p.Remove("targetTileIndex");p.Remove("targetGuid");
            Assert(Rejected(()=>Tile(null)),"An alias supplied the missing primary defender.");
        });
        Run("BridgeIntent289 stationary orders cannot silently ignore path settings",()=>
        {
            var p=StrictInput.Parameters(new Dictionary<string,string>
                {["attackerArmyGuid"]="17",["targetGuid"]="83",["tileIndex"]="0",["useInstantResolve"]="false"});
            StrictInput.ForbidRoute(p);
            foreach(string key in PlayerRouteInput.Keys)
            {
                foreach(string value in key=="maxTurns"?new[]{"1"}:key=="forcedPenultimateTile"?new[]{"0"}:new[]{"false","true"})
                {
                    p[key]=value;
                    Assert(Rejected(()=>StrictInput.ForbidRoute(p)) && p[key]==value,"Ignored route field "+key);
                }
                p.Remove(key);
            }
            StrictInput.ForbidRoute(p);
            var v=FieldView();
            var direct=Choose(v,"attack","armyId","33","targetId","500","mode","direct","useInstantResolve","false");
            var move=Choose(v,"attack","armyId","33","targetId","500","mode","move","maxTurns","2","acceptDirectTransition","false");
            Assert(direct?.ActionType=="create_battle" && move?.ActionType=="goto_and_create_battle" &&
                move.Parameters["acceptDirectTransition"]=="false","A legitimate movement option or order changed.");
            StrictInput.ForbidRoute(direct!.Parameters);
        });
        Run("BridgeIntent289 the Bridge checks the chosen defender and each stationary branch before posting",()=>
        {
            const string root="src/HumankindLLMBridge/Orders/";
            string military=V065Code(root+"MilitaryAndCombatOrders.cs");
            string settlement=V065Code(root+"SettlementAndEconomyOrders.cs");
            static bool InOrder(string source,params string[] tokens)
            {
                int start=0;
                foreach(var token in tokens)
                {
                    int i=source.IndexOf(token,start,StringComparison.Ordinal);
                    if(i<0)return false;
                    start=i+token.Length;
                }
                return true;
            }
            const string guard="StrictInput.ForbidRoute(p);";
            Assert(InOrder(military,"case attack_target:","case create_battle:","case goto_and_create_battle:",
                "target=RequireUlong(p,targetGuid)","requested=StrictInput.AttackTile(p,target,ResolveOptionalTileIndex(p))",
                "TryResolveVisibleAttackTarget(","requested.Value!=tile","new OrderGoToAndCreateBattle(",guard,
                "new OrderCreateBattle(","PostAndWaitOrder("),"Attack intent checks were bypassed.");
            Assert(InOrder(military,"new OrderGoToAndCutForest(",guard,"new OrderCutForest ",
                "new OrderGoToAndUseSettlerAbility(",guard,"new OrderUseSettlerAbility",
                "new OrderGoToAndJoinBattle(",guard,"new OrderJoinBattle(") &&
                InOrder(settlement,"if (key==found_outpost)",guard,"new OrderArmySettle ","new OrderGoToAndSettle("),
                "A stationary branch lost its route guard.");
        });
        Run("Live formation orders bind the exact operation, selected units, route and receiver",()=>
        {
            var v=FieldView();
            string[] merge=["op","merge","squadronId","700","units","72","targetSquadronId","701"];
            Assert(Choose(v,"air_command",merge)==null &&
                Choose(v,"air_command",[..merge,"x","0","y","0"])==null &&
                Choose(v,"air_command",[..merge,"x","1","y","0","targetId","702"])==null,
                "Squadron merge supplied or replaced a destination or receiver.");
            var q=Choose(v,"air_command",[..merge,"x","1","y","0"]);
            Assert(q?.ActionType=="merge_squadron" && q.Parameters["tileIndex"]=="1" &&
                q.Parameters["unitGuids"]=="72" && q.Parameters["targetSquadronGuid"]=="701" &&
                FieldOperationRules.Check(v,q.ActionType,q.Parameters)==null,"Explicit air merge changed.");
            string[] patrol=["op","patrol","squadronId","700","units","72,71"];
            Assert(Choose(v,"air_command",patrol)==null &&
                Choose(v,"air_command",[..patrol,"enabled","true","x","0","y","0"])==null &&
                Choose(v,"air_command","op","disband","squadronId","700")==null &&
                Choose(v,"air_command","op","fly_to","squadronId","700","x","0","y","0","enabled","false")==null &&
                Choose(v,"air_command","op","air_strike","squadronId","700","x","0","y","0")==null,
                "An air order silently discarded a selection or invented a patrol setting.");
            var p=Choose(v,"air_command",[..patrol,"enabled","false"]);
            Assert(p?.Parameters["enabled"]=="false" && p.Parameters["unitGuids"]=="72,71",
                "An explicit false or the ordered unit list was lost.");
            Assert(Choose(v,"army_transfer","armyId","33","op","disband_all")==null &&
                Choose(v,"army_upkeep","armyId","33","op","split","units","31","x","1","y","0")==null &&
                Choose(v,"army_transfer","armyId","33","op","split","units","31,,32","x","1","y","0")==null &&
                Choose(v,"army_transfer","op","merge","units","31","targetArmyId","55")==null &&
                Choose(v,"army_upkeep","op","disband_all","armyId","33","unitId","31")==null &&
                Choose(v,"army_upkeep","op","cancel_move","armyId","33","maxTurns","2")==null &&
                Choose(v,"army_upkeep","op","reinforce","armyId","33","battleId","88","targetTile","2")==null &&
                Choose(v,"army_upkeep","op","move_reinforce","armyId","33","battleId","88","x","2","y","0")==null,
                "A malformed or unrelated army selection reached dispatch.");
            string[] move=["op","move_reinforce","armyId","33","battleId","88","x","0","y","0","maxTurns","17"];
            var go=Choose(v,"army_upkeep",[..move,"forcedPenultimateTile","0","acceptDirectTransition","false"]);
            Assert(go?.ActionType=="goto_and_join_battle" && go.Parameters["maxTurns"]=="17" &&
                go.Parameters["tileIndex"]=="0" && go.Parameters["battleGuid"]=="88" &&
                go.Parameters["forcedPenultimateTile"]=="0" && go.Parameters["acceptDirectTransition"]=="false" &&
                !go.Parameters.ContainsKey("acceptHostileAtDestination"),"Route options were lost or supplied by the translator.");
        });

        Run("Military toggles, attack mode, agent target and siege action are never inferred",()=>
        {
            var v=FieldView();
            string[] actor=["armyId","33","targetId","500"];
            Assert(Choose(v,"attack",actor)==null && Choose(v,"attack",[..actor,"mode","direct"])==null &&
                Choose(v,"attack",[..actor,"mode","move"])==null &&
                Choose(v,"attack",[..actor,"mode","move","maxTurns","3","useInstantResolve","false"])==null &&
                Choose(v,"attack",[..actor,"mode","direct","useInstantResolve","false","maxTurns","3"])==null &&
                Choose(v,"attack",[..actor,"mode","move","maxTurns","3"])?.ActionType=="goto_and_create_battle",
                "The attack changed mode or ignored a movement or instant choice.");
            string[] spy=["op","track_army","armyId","33","x","2","y","0","unitId","31"];
            Assert(Choose(v,"agent_action",spy)==null && Choose(v,"agent_action",[..spy,"targetArmyId","500"])?.Parameters["targetGuid"]=="500" &&
                Choose(v,"agent_action","op","watch_city","armyId","33","x","2","y","0","unitId","31","stop","false")==null &&
                Choose(v,"agent_action","op","watch_city","armyId","33","x","2","y","0")==null &&
                Choose(v,"agent_action","op","decoy","armyId","33","x","2","y","0","unitId","31","stop","false")==null,
                "The target was picked by position or a conflicting operation was accepted.");
            Assert(Choose(v,"auto_explore","armyId","33")==null &&
                Choose(v,"auto_explore","armyId","33","enabled","false","maxTurns","5")==null &&
                Choose(v,"battle_command","battleId","9","action","auto_deploy")==null &&
                Choose(v,"battle_command","battleId","9","action","end_round","mode","instant")==null &&
                Choose(v,"siege_command","battleId","9","action","assault","enabled","true")==null &&
                Choose(v,"siege_command","battleId","9")==null &&
                Choose(v,"battle_command","battleId","9","action","ai","enabled","false")?.Parameters["enabled"]=="false",
                "An order inferred a state or dropped a conflicting argument.");
            Assert(MilitaryOrderArguments.AutomationRequested("attack",new(){{"useInstantResolve","true"}}) &&
                !MilitaryOrderArguments.AutomationRequested("attack",new(){{"useInstantResolve","false"}}) &&
                !MilitaryOrderArguments.AutomationRequested("attack",new(){{"mode","move"}}) &&
                MilitaryOrderArguments.AutomationRequested("battle_command",new(){{"action","ai"},{"enabled","true"}}) &&
                !MilitaryOrderArguments.AutomationRequested("battle_command",new(){{"action","auto_deploy"},{"enabled","false"}}),
                "The manual combat policy failed to separate explicit automation from disabling it.");
        });

        Run("One submission requires one same-seat same-turn reply with matching command ID and name",()=>
        {
            const string secret="irrelevant reply content";
            static GameActionResultDto Reply(string id="explicit",string op="toggle_auto_explore") =>
                new(){ActionId=id,ActionType=op,Succeeded=true,OrderResponse="Processed",Message=secret};
            foreach (string issue in new[]{"wrong-id","wrong-name","extra","empty","seat","turn","transport","exception","no-ticket"})
            {
                var view=FieldView();
                var fixture=new ScriptedObservations();
                var reply=new GameActionBatchResponse{EmpireIndex=1,Turn=127,TotalCommands=1,Results=[Reply()]};
                switch(issue)
                {
                    case "wrong-id": reply.Results=[Reply("other")];break;
                    case "wrong-name": reply.Results=[Reply(op:"move_army")];break;
                    case "extra": reply.Results.Add(Reply()); break;
                    case "empty": reply.Results.Clear();break;
                    case "seat": reply.EmpireIndex=0;break;
                    case "turn": reply.Turn--;break;
                    case "exception": reply.Results[0].Succeeded=false;reply.Results[0].OrderResponse="Exception";break;
                    case "no-ticket": reply.Results[0].Succeeded=false;reply.Results[0].OrderResponse="NullTicket";break;
                }
                if (issue=="transport")fixture.Miss();else fixture.Add(reply);
                fixture.Replies.Enqueue(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
                using var bridge=new BridgeApiClient(new HttpClient(fixture){BaseAddress=new Uri("http://test.invalid")});
                var ctx=new ToolSessionContext(127,1,new ArenaMatchConfig(),bridge,null!,null!);
                var result=new SimulationOrderToolHandler().ExecuteAsync(ctx,
                    new(){Id="explicit",Name="auto_explore"},TurnToolCatalog.AllSpecs["auto_explore"],
                    new(){{"armyId","33"},{"enabled","false"}},view,default).GetAwaiter().GetResult();
                Assert(result.ErrorCode=="PendingOrUnverified" && result.Feedback.Contains("Do not resubmit") &&
                    !result.Feedback.Contains(secret) && result.AuditedActions.Count==1 &&
                    result.AuditedActions[0].Res.ActionId=="explicit" && result.AuditedActions[0].Res.ActionType=="toggle_auto_explore" &&
                    OrderAudit.Kind(result.AuditedActions[0].Res)==OrderAudit.Pending &&
                    fixture.Requests.Count(r=>r.StartsWith("POST "))==1 && fixture.Requests.Last().StartsWith("GET "),
                    issue+" "+result.Feedback);
            }
        });

        Run("A visible siege is a public marker for a nonparty, never hidden combat data or controls",()=>
        {
            var v=FieldView(0);
            var s=new SiegeSummaryDto{ViewerRole="ThirdPartyVisible",IsVisibleToViewer=true,
                BesiegerEmpireIndex=1,DefenderEmpireIndex=2,TileIndex=1,Column=1,Row=0};
            v.Military.ActiveSieges=[s];
            bool Valid()=>BattleScope.IsSafe(v,[0,1,2]);
            Assert(Valid(),"A current visible marker was lost.");
            s.BesiegersCombatStrength=0;Assert(!Valid(),"Real zero leaked a private strength.");s.BesiegersCombatStrength=null;
            s.MilitiaFatigueStock=19;Assert(!Valid(),"Fatigue leaked.");s.MilitiaFatigueStock=null;
            s.BattleGuid=7;Assert(!Valid(),"Hidden battle identifier accepted.");s.BattleGuid=0;
            s.BesiegingArmyGuids.Add(999);Assert(!Valid(),"Unknown army crossed the siege boundary.");
            s.BesiegingArmyGuids.Clear();
            s.CanLaunchAssault=true;Assert(!Valid(),"A third party received controls.");s.CanLaunchAssault=null;
            s.IsVisibleToViewer=false;Assert(!Valid(),"An invisible marker was shown.");
            s.IsVisibleToViewer=true;s.ViewerBattleSlot=0;
            Assert(!Valid(),"A marker referenced a battle absent from this seat.");
            v.Meta.NumberOfMajorEmpires=4;
            v.Meta.KnownFameStandings=[new(){EmpireIndex=0,IsSelf=true},new(){EmpireIndex=1},new(){EmpireIndex=2}];
            var observation=new BattleCompleteState{ViewerBattleSlot=0,BattleType="Siege",BattleState="Siege",
                ArenaSize=-1,BattleTileIndex=1,BattleColumn=1,BattleRow=0};
            v.Military.ActiveBattles.Add(observation);
            Assert(Valid(),"A present observer-local slot required a hidden siege ID.");
            observation.BattleType="Field";Assert(!Valid(),"A field observation was joined to a siege.");
            observation.BattleType="Siege";observation.BattleColumn=observation.BattleTileIndex=2;
            Assert(!Valid(),"Unrelated marker was linked to this siege.");
            observation.BattleColumn=observation.BattleTileIndex=1;
            s.ViewerBattleSlot=1;Assert(!Valid(),"Unassigned battle slot accepted.");
        });
        Run("An army on a visible district does not silently change the selected siege into a field engagement",()=>
        {
            var v=FieldView();var h=v.Map.ExploredHexTiles[2];
            h.DistrictName="Extension_Base_Industry";h.TerritoryIndex=77;
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=77,OwnerEmpireIndex=2,SettlementGuid=310});
            var args=new Dictionary<string,string>{{"armyId","33"},{"x","2"},{"y","0"},{"mode","direct"},{"useInstantResolve","false"}};
            var (error,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand("test","attack",args,v);
            Assert(cmd==null && error?.Contains("SelectVisibleTarget")==true,"Occupied district defaulted to the army.");
            var chosen=Choose(v,"attack","armyId","33","targetId","171","x","2","y","0","mode","direct","useInstantResolve","false");
            Assert(chosen?.Parameters.GetValueOrDefault("targetGuid")=="171","Explicit district lost.");
            string preview=InspectionAndMetaToolHandler.FormatBattlePreviewResult(v,v.Military.OwnArmies[0],
                new(){Succeeded=true,IsValid=true,DefenderGuid=171,DefenderKind="MainBorough",DefenderSettlementGuid=310,
                    BattleTileIndex=2,BattleColumn=2,BattleRow=0},33);
            Assert(preview.Contains("targetId=\"171\"") && preview.Contains("ambiguous"),"No exact targeting hint.");
            h.DistrictName="";
            Assert(Choose(v,"attack","armyId","33","x","2","y","0","mode","direct","useInstantResolve","false")==null &&
                Choose(v,"attack","armyId","33","targetId","500","mode","direct","useInstantResolve","false")?.Parameters["targetGuid"]=="500",
                "Army attack must bind the caller's target ID.");
        });
        Run("Explicit coordinates must be integers within this world, including optional targets",()=>
        {
            var v=FieldView();
            foreach(string[] location in new string[][]{
                ["x","bad","y","bad"],["x","","y",""],["x","5","tileIndex","5"],["tileIndex","-1"],
                ["targetTileIndex","120"],["x","0","y","0","tileIndex","1"],["x","0","y","0","column","1"],
                ["x","1","y","0","destinationTile","bad"],["row","bad","column","1"],["x","12","y","1"]})
            {
                Assert(Choose(v,"found_outpost",["armyId","33","mode","move","maxTurns","8","convertIntoCity","false",..location])==null &&
                    Choose(v,"attack",["armyId","33","targetId","500","mode","direct","useInstantResolve","false",..location])==null,"Malformed position was dropped.");
            }
            Assert(Choose(v,"found_outpost","armyId","33")==null &&
                Choose(v,"move_army","armyId","33","targetX","1","targetY","1","tileIndex","13","maxTurns","3")?.Parameters["tileIndex"]=="13" &&
                Choose(v,"attack","armyId","33","targetId","bad","x","2","y","0")==null,"An argument was lost.");
            v.Military.VisibleForeignArmies.Add(new(){OwnerEmpireIndex=2,ArmyGuid=501,TileIndex=2});
            Assert(Choose(v,"attack","armyId","33","x","2","y","0")==null &&
                Choose(v,"attack","armyId","33","targetId","500","mode","direct","useInstantResolve","false")!=null,"Multiple targets require explicit selection.");
        });
        Run("Explicit city and exploration controls never substitute the only city or enable silently",()=>
        {
            var v=FieldView();
            v.Settlements.Add(new(){SettlementGuid=44,Status="City",IsAbleToProduce=true});
            Assert(Choose(v,"attach_outpost","outpostId","88")==null && Choose(v,"upgrade_outpost","cityId","88")==null &&
                Choose(v,"city_buyout","cityId","44")==null && Choose(v,"auto_explore","armyId","33")==null &&
                Choose(v,"auto_explore","armyId","33","enabled","maybe")==null &&
                Choose(v,"auto_explore","armyId","33","enabled","false")?.Parameters["enabled"]=="false","Selection changed.");
            foreach(string op in new[]{"enqueue_construction","buyout_construction","remove_construction","adjust_workplace_population"})
            {
                var (batch,_)=CommandPreFlightSanitizer.SanitizeBatch(v,[new(){ActionType=op,Parameters=new(){{"settlementGuid","invalid"}}}]);
                Assert(batch.Count==0 || batch[0].Parameters["settlementGuid"]=="invalid","Missing ID inferred.");
            }
        });
        Run("Minor patronage streams, active congress votes and surrender operations need explicit choices",()=>
        {
            var v=FieldView();
            Assert(Choose(v,"minor_action","op","patronize","minorId","7")==null &&
                Choose(v,"minor_action","op","give","minorId","7")==null &&
                Choose(v,"minor_action","op","patronize","minorId","263","currency","Money","level","High")==null &&
                Choose(v,"minor_action","op","set_streams","minorId","7","moneyLevel","Medium")==null &&
                Choose(v,"minor_action","op","set_streams","minorId","7","moneyLevel","None","influenceLevel","High")==null &&
                Choose(v,"minor_action","op","patronize","minorId","7","currency","Money","level","Low")!=null,"A stream was guessed.");
            v.Diplomacy.InternationalCongress=CongressExample();
            Assert(Choose(v,"congress_action","op","vote_crisis","side","targeted")==null &&
                Choose(v,"congress_action","op","vote_crisis","side","typo","crisisId","1")==null &&
                Choose(v,"congress_action","op","vote_crisis","side","targeted","crisisId","0")?.Parameters["action"]=="SideWithCrisisTargeted" &&
                Choose(v,"congress_action","op","vote_civic","choice","0")!=null &&
                Choose(v,"congress_action","op","vote_civic")==null &&
                Choose(v,"surrender_terms","empireId","2")==null,"A vote or a peace offer was chosen implicitly.");
        });
        Run("Trade reduction targets one current partner license and explicit purchases preserve quantities",()=>
        {
            var v=FieldView();
            var a=new TradePartnerStateDto{IsStrategicTradeAllowed=true,Offers={
                new(){ResourceType="Resource01",ResourceName="Strategic01",PurchasedCount=2,AvailableCount=2,IsStrategic=true,
                    IncreaseTradeFailures="InvalidAmountSelected",DecreaseTradeFailures="None"},
                new(){ResourceType="Resource02",ResourceName="Strategic02",PurchasedCount=1,AvailableCount=4,AffordableCount=2,
                    IsStrategic=true,MoneyCost=80,IncreaseTradeFailures="None",DecreaseTradeFailures="None"},
                new(){ResourceType="Resource03",ResourceName="Strategic03",AvailableCount=3,AffordableCount=1,IsStrategic=true}}};
            v.Diplomacy.MajorRelations.Clear();
            v.Diplomacy.MajorRelations.Add(new(){OtherEmpireIndex=2,ExternalTrade=a});
            GameActionCommandDto? Trade(params string[] pairs)=>Choose(v,"trade_buy",["empireId","2",..pairs]);
            Assert(Trade("op","cancel")==null && Trade("op","cancel","resource","")==null &&
                Trade("op","cancel","resource","Resource01,Strategic01")==null &&
                Trade("op","cancel","resource","Resource01","cancelAll","true")==null &&
                Trade("op","buy","category","Strategic","resource","Resource02")==null &&
                Trade("op","buy","resource","Strategic")==null && Trade("op","buy","resource","Strategic01")==null &&
                Trade("op","buy","resource","Strategic02","count","-1")==null &&
                Trade("op","buy","resource","Strategic02","count","1","buyAllAffordable","true")==null,"Implicit batch or stale purchase.");
            var all=Trade("op","cancel","cancelAll","true");
            var buy=Trade("op","buy","resource","Strategic02","count","2")!;
            var limit=Trade("op","buy","resource","Resource02","buyAllAffordable","true")!;
            var over=Trade("op","buy","resource","Resource02","count","4")!;
            Assert(all==null && buy.Parameters["count"]=="2" &&
                limit.Parameters["count"]=="3" && SimulationOrderToolHandler.ValidateAgainstLiveState(over,v)?.Contains("TradeBudget")==true &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(limit,v)==null,"Incorrect quantity or quote.");
            var cut=Trade("op","reduce","resource","Strategic01","count","1");
            Assert(cut?.ActionType=="trade_resource" && cut.Parameters["count"]=="1" &&
                cut.Parameters["resourceType"]=="Resource01" && cut.Parameters["quote"]==TradeSelection.Review(a,cut.Parameters) &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(cut,v)==null,"Cannot keep one existing license with purchasing blocked.");
            Assert(Trade("op","reduce","resource","Strategic01","count","0")?.Parameters["count"]=="0" &&
                Trade("op","reduce","resource","Strategic01","count","2")==null &&
                Trade("op","reduce","resource","Strategic01")==null &&
                Trade("op","reduce","resource","Strategic01,Strategic02","count","1")==null &&
                Trade("op","buy","resource","Strategic01","count","1")==null &&
                Trade("op","reduce","resource","Strategic02","count","2")==null &&
                Trade("op","cut","resource","Strategic01","count","1")==null &&
                Trade("op","cancel","resource","Strategic01","count","0")==null,
                "An ambiguous direction silently changed trade licenses.");
            a.Offers[0].DecreaseTradeFailures="OnGoingCrisis";
            Assert(Trade("op","reduce","resource","Strategic01","count","0")==null && Trade("op","reduce","resource","Strategic01","count","1")==null &&
                TradeSelection.Review(a,cut!.Parameters)!=cut.Parameters["quote"] &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(cut,v)?.Contains("TradeCancelBlocked")==true,
                "An obsolete reduction survived a new crisis.");
            a.Offers[0].DecreaseTradeFailures="None";
            var p=buy.Parameters;
            Assert(p["quote"].Length==64 && TradeSelection.Review(a,p)==p["quote"] && TradeSelection.CanAdjust(a.Offers[1],3) &&
                !TradeSelection.CanAdjust(a.Offers[1],4) && !TradeSelection.CanAdjust(a.Offers[1],1),"Wrong budget bound.");
            a.Offers[2].MoneyCost+=1;
            Assert(TradeSelection.Review(a,p)==p["quote"],"Unselected resource changed the quote.");
            a.Offers[1].MoneyCost+=1;
            Assert(TradeSelection.Review(a,p)!=p["quote"],"Expired price accepted.");
        });
    }
}
