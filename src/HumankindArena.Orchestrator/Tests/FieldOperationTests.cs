using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static EmpireCompleteHumanView FieldView(int seat=1)
    {
        var v=TacticalView(seat);
        var m=v.Military;
        m.ActiveBattles.Clear();
        m.OwnSquadrons.Add(new()
        {
            OwnerEmpireIndex=seat, SquadronGuid=700, TileIndex=0, OwnRosterVerified=true, IsLockedByBattle=false,IsLockedByAirStrike=false,UnitCount=2,
            Units={
                new() {UnitGuid=71, DefinitionName="Test01",OwnAbilityTags=new(){"AirStrike","Interceptor"},
                    HealthRatio=1,Operations=new(){FlightState="Idle",StrikeRadius=3,BombardPerTurn=2},MovementRatio=0.5f},
                new() {UnitGuid=72, DefinitionName="Test02",OwnAbilityTags=new(){"AirStrike"}, HealthRatio=1,
                    Operations=new(){FlightState="Idle"},MovementRatio=1}
            }
        });
        m.OwnSquadrons.Add(new()
        {
            OwnerEmpireIndex=seat,SquadronGuid=701,TileIndex=1,Column=1,OwnRosterVerified=true,IsLockedByBattle=false,IsLockedByAirStrike=false,UnitCount=1,
            Units={new(){UnitGuid=73,DefinitionName="Test03",OwnAbilityTags=new(){"MissileStrike"},HealthRatio=1,
                Operations=new(){FlightState="Idle"}}}
        });
        m.OwnArmies.Add(new(){OwnerEmpireIndex=seat,ArmyGuid=33,TileIndex=0,IsLocked=false,IsIntelGatherer=true,
            Units={new() {UnitGuid=31,DefinitionName="Scout",HealthRatio=1,OwnCondition=new(),OwnAbilityTags=new(){"WatchCity","TrackArmy","ArmyDecoy"}},
                   new() {UnitGuid=32,DefinitionName="Support",HealthRatio=1,Operations=new(){BombardPerTurn=2}, OwnAbilityTags=new(){"Artillery"}}}});
        m.VisibleForeignArmies.Add(new() {OwnerEmpireIndex=(seat+1)%4,ArmyGuid=500,TileIndex=2,Column=2});
        v.Map.ExploredHexTiles[2].VisibleArmyGuid=500;
        return v;
    }

    private static void RunFieldOperationTests(Action<string,Action> Run)
    {
        Run("R279 losing contact does not establish destruction of an army", () =>
            Assert(R279AgentContactTests.Run(true) == 136, "Incomplete contact checks."));
        Run("T356 a remaining 0.3 percent can move the final hex. A vanished army never proves arrival",()=>
        {
            var v=FieldView();var a=v.Military.OwnArmies.Single(x=>x.ArmyGuid==33);
            a.TileIndex=1;a.Column=1;a.Row=0;a.MovementSpeed=8;a.GoToDestinationTileIndex=2;
            a.Units.ForEach(x=>x.MovementRatio=0.003f);
            int stable=0;
            Assert(TurnStartMovementSettler.IsArmyPendingAutoMove(a) &&
                SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(a,2,127,0,0.004f,12,ref stable),
                "Rounded a positive movement balance down to zero.");
            a.Units.ForEach(x=>x.MovementRatio=0);
            Assert(!TurnStartMovementSettler.IsArmyPendingAutoMove(a) &&
                !SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(a,2,127,0,0.003f,13,ref stable),
                "Waited for exhausted movement.");
            var w=FieldView();w.Meta.SandboxFrame++;
            var cmd=new GameActionCommandDto{ActionId="finish-step",ActionType="move_army",Parameters=new(){{"armyGuid","33"},{"tileIndex","2"}}};
            var ok=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderGoTo",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ok,v,w).Outcome==OrderOutcomeKind.Applied;
            var other=w.Military.OwnArmies.Single(x=>x.ArmyGuid==33);
            other.TileIndex=3;other.Column=3;other.Row=0;
            Assert(!Applied(),"Unrelated movement satisfied command.");
            other.TileIndex=2;
            Assert(!Applied(),"Contradictory coordinates certified arrival.");
            other.Column=2;
            ok.PostOrderResponseValue=null;
            Assert(!Applied(),"A missing native result certified arrival.");
            ok.PostOrderResponseValue=1;
            Assert(Applied(),"Arrival missing.");
            w.Military.OwnArmies.Remove(other);
            Assert(!Applied(),"Missing army treated as successful merge or capture.");
        });
        RunAirMission19Tests(Run);
        RunFlightReview307Tests(Run);
        Run("Busy squadron refresh reads only its own mission and preserves the current load",()=>
        {
            var v=FieldView();var busy=FieldView();var back=FieldView();
            v.Military.OwnSquadrons[0].IsLockedByAirStrike=true;
            busy.Meta.SandboxFrame++;busy.Military.OwnSquadrons[0].Units[0].Operations.FlightState="OnMission";
            back.Meta.SandboxFrame+=2;
            int reads=0;
            EmpireCompleteHumanView Check(ulong id)=>SimulationOrderToolHandler.ReadMissionReturnAsync(v,id,
                (_,_)=>Task.FromResult(++reads==1?busy:back),CancellationToken.None).GetAwaiter().GetResult();
            Assert(Check(701)==v && reads==0,"Unrelated formation held a mission.");
            Assert(Check(700)==back && reads==2,"Returned before the correct roster settled.");
            back.Meta.LoadId="changed";reads=0;
            try {Check(700);throw new Exception("New load returned.");}
            catch(InvalidDataException){}
        });
        Run("Visible movement range binds the current army and rejects mixed-load, fogged, occupied or repeated cells",()=>
        {
            var v=FieldView();
            var a=FieldOperationRules.Army(v,33);
            a.Units.ForEach(x=>x.MovementRatio=1);
            var pick=MovementSearch.Select(v,33,2);
            Assert(pick!=null && pick.Current(v) && MovementSearch.Select(v,500,2)==null && MovementSearch.Select(v,33)==null,"Cross-seat range.");
            var reply=new MovementRange{Selection=pick,PathResultStatus="Success",SandboxFrame=335,VisibleStops=[1]};
            Assert(reply.Safe(v,pick),"Dropped visible candidate.");
            foreach(int[] bad in new int[][]{[2],[1,1],[0],[3],[-1],[120]})
            {
                reply.VisibleStops=bad.ToList();
                Assert(!reply.Safe(v,pick),"Masked cell was returned.");
            }
            reply.VisibleStops=[1];reply.SandboxFrame=330;
            Assert(!reply.Safe(v,pick),"Old result.");
            reply.SandboxFrame=335;
            int queries=0;
            ToolProcessOutcome Read(int seat,string id)=>LiveMovementPanel.ReadAsync(v,seat,v.Meta.Turn,"range:"+id,null,
                (s,_)=>{queries++;return Task.FromResult<MovementRange?>(reply);},CancellationToken.None).GetAwaiter().GetResult();
            Assert(Read(1,"33:2").Feedback.Contains("(1,0)") && !Read(0,"33:2").Succeeded && !Read(1,"500:2").Succeeded && !Read(1,"33").Succeeded &&
                !Read(1,"33:all").Succeeded && queries==1,"Invalid selection queried game.");
            v.Meta.LoadId="different";
            Assert(!reply.Safe(v,pick),"Reused load.");
            v.Meta.LoadId="current";a.Units[0].MovementRatio=0.125f;
            Assert(!reply.Safe(v,pick),"Stale movement.");
            a.Units[0].MovementRatio=1;
            a.IsLocked=true;
            Assert(!pick!.Current(v),"A lock change invalidates the old query.");
            a.IsLocked=false;
            v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            Assert(!reply.Safe(v,pick),"Lost sight.");
        });
        Run("A route request never silently selects the first army",()=>
        {
            var v=FieldView();
            var ctx=new ToolSessionContext(v.Meta.Turn,v.Meta.EmpireIndex,new(),null!,new ManualRepository(),null!);
            var call=new LlmToolCall{Id="read",Name="map_route",ArgumentsJson="""{"x":1,"y":0}"""};
            var result=new InspectionAndMetaToolHandler().ExecuteAsync(ctx,call,TurnToolCatalog.AllSpecs["map_route"],
                TurnToolCatalog.ParseArgumentsToStringMap("map_route",call.ArgumentsJson),v,CancellationToken.None).GetAwaiter().GetResult();
            Assert(!result.Succeeded && result.ErrorCode=="InvalidArmy" && result.AuditedActions.Count==0,"Implicit army selection.");
        });
        Run("T356 concurrent reports and follow-up messages stay in the correct seat, load, and frame",()=>
        {
            var v=FieldView();
            var updates=new ParticipantUpdates();
            updates.Seed(v);
            var notices=new List<string>();
            OwnStrikeReport Loss(int viewer)=>new(){Viewer=viewer,TileIndex=2,Action="MissileStrike",OwnLandLosses=1,OwnNavalLosses=0,OwnDistrictLosses=0,OwnAirLosses=0,OwnWarSupportGain=-1};
            v.Military.OwnStrikeReports=[Loss(1),Loss(2)];
            v.IncomingTelegrams.Add(new(){TelegramId=1,SenderEmpireIndex=2,RecipientEmpireIndex=1,Turn=127,Message="private"});
            v.IncomingTelegrams.Add(new(){TelegramId=2,SenderEmpireIndex=2,RecipientEmpireIndex=0,Turn=127,Message="foreign"});
            updates.Observe(v,notices);
            Assert(notices.Count==2 && notices.Any(x=>x.Contains("1 new message") && x.Contains("E2")) &&
                notices.Any(x=>x.Contains("land=1") && x.Contains("war support change=-1")) &&
                !notices.Any(x=>x.Contains("private") || x.Contains("foreign")),"Reports crossed players or lost the event.");
            string panel=EnginePanelInspector.InspectPanel(v,"military","reports");
            Assert(panel.Split("land=1").Length==2 && PlayerMissionReports.Summary(v).Contains("1 on file"),
                "Included an observer's row.");
            v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
            updates.Observe(v,notices);
            Assert(PlayerMissionReports.Summary(v)=="","Reported a target after loss of vision.");
            v.Map.ExploredHexTiles[2].VisibilityState="LiveVisible";
            updates.Observe(v,notices);
            Assert(notices.Count==2,"Duplicate notice.");
            v.Military.OwnStrikeReports.Add(Loss(1));
            updates.Observe(v,notices);
            Assert(notices.Count==3,"A distinct identical loss was dropped.");
            v.Meta.LoadId="other";
            v.Military.OwnStrikeReports.Add(Loss(1));
            updates.Observe(v,notices);
            Assert(notices.Count==3,"Load mix.");
        });
        Run("T273 zero movement cannot by itself prevent a direct attack on a visible adjacent army",()=>
        {
            var v=FieldView();var army=v.Military.OwnArmies[0];army.TileIndex=1;army.Column=1;
            foreach (var u in army.Units)u.MovementRatio=0;
            bool Active()=>ActionAvailabilityEvaluator.EvaluateToolAvailability("attack",v).Item1;
            Assert(Active(),"Zero-MP adjacent target was suppressed.");
            v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
            Assert(!Active(),"Fogged contact mounted an action.");
            v.Map.ExploredHexTiles[2].VisibilityState="LiveVisible";
            army.IsLocked=true;Assert(!Active(),"Locked unit enabled an action.");
        });
        Run("Formation buttons expose only own costs and restrictions without target guesses or foreign rosters",()=>
        {
            foreach(int seat in Enumerable.Range(0,4))
            {
                var v=FieldView(seat);
                Assert(FormationRoster.Select(v,false,500)==null,"Foreign formation selected.");
                var selection=FormationRoster.Select(v,true,700);
                var row=new FormationButton{Name="HealUnits",Money=18,MoneyExact=18m,Ready=true};
                var menu=new FormationMenu{Selection=selection,Frame=v.Meta.SandboxFrame,Buttons={row}};
                string Panel()=>LiveFormationPanel.ReadAsync(v,seat,v.Meta.Turn,"actions:squadron:700",null,
                    (_,_)=>Task.FromResult<FormationMenu?>(menu),CancellationToken.None).GetAwaiter().GetResult().Feedback;
                Assert(Panel().Contains("Money=18"),"Own costs lost.");
                row.Name="AirStrike";
                Assert(menu.Safe(selection),"A native visible button was removed by a name allowlist.");
                row.Targets=[new(){Tile=3,Entity=500}];
                Assert(!menu.InView(v),"Availability of an unseen target leaked.");
                row.Targets=null;
                row.Ready=null;row.Money=null;row.OwnRestrictions=["TargetOutOfRange"];
                Assert(!menu.Safe(selection),"Foreign location check leaked.");
                row.OwnRestrictions=["DontHaveAbility"];
                row.FailureFlags=[new(){EnumType="SquadronActionFailureFlags",MaskHex="0x1",Names=["DontHaveAbility"]}];
                Assert(menu.Safe(selection) && Panel().Contains("DontHaveAbility"),"Own ability flag lost.");
                v.Military.OwnSquadrons[0].Units[0].UnitGuid=1000;
                Assert(!Panel().Contains("DontHaveAbility") && !selection.Matches(v),"Stale roster accepted.");
            }
        });
        Run("Field operations panel binds squadron and specialist identities to each own roster", () =>
        {
            foreach (int me in Enumerable.Range(0,4))
            {
                var v=FieldView(me);
                string unit=EnginePanelInspector.InspectPanel(v,"military","squadron:700");
                Assert(unit.Contains("unitId=71") && unit.Contains("Flight=Idle") && unit.Contains("Radius=3") &&
                    !unit.Contains("unitId=73") && unit.Contains("CapacityPerTurn=2"),"Missing own aircraft or extra squadron.");
                Assert(EnginePanelInspector.InspectPanel(v,"military","operations").Contains("unitId=32") &&
                    EnginePanelInspector.InspectPanel(v,"military","air").Contains("squadronId=701"),"Specialist panel missing.");
                Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("air_command",v).IsAvailable,"Owned squadron hidden.");
                v.Military.OwnSquadrons[0].OwnerEmpireIndex=(me+1)%4;
                v.Military.OwnSquadrons[1].OwnRosterVerified=false;
                Assert(!EnginePanelInspector.InspectPanel(v,"military","squadron:700").Contains("unitId=71") &&
                    !ActionAvailabilityEvaluator.EvaluateToolAvailability("air_command",v).IsAvailable,"Foreign or incomplete roster accepted.");
            }
        });
        Run("Exact parent membership rejects duplicate, unrelated, hidden, stale and unqualified strike selections", () =>
        {
            var v=FieldView();
            bool Ok(string ids="71",string cell="2") => FieldOperationRules.Check(v,"air_strike",
                new Dictionary<string,string>{{"squadronGuid","700"},{"unitGuids",ids},{"tileIndex",cell}})==null;
            Assert(Ok("71,72") && !Ok("71,71") && !Ok("71,73") && !Ok("71,") && !Ok("999") && !Ok("0")
                && Ok("71","1") && !Ok("71","3"),"Strike identity/visibility check.");
            v.Military.OwnSquadrons[0].Units[0].Operations.FlightState="OnMission";
            Assert(Ok() && Ok("72"),"Local flight-state inference excluded a selected unit before native validation.");
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            Assert(Ok("72") && !FieldOperationRules.VisibleForeignEntity(v,2),"An empty visible tile became a foreign entity.");
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=500;
            v.Military.OwnSquadrons[0].OwnRosterVerified=false;
            Assert(!Ok("72"),"Uncertain roster accepted.");
        });
        Run("Operations distinguish turn capacity from patrol state and require a real change", () =>
        {
            var v=FieldView();
            var p=new Dictionary<string,string>{{"squadronGuid","700"},{"unitGuids","71"},{"enabled","true"}};
            Assert(FieldOperationRules.Check(v,"toggle_squadron_patrol",p)==null,"Patrol rejected.");
            v.Military.OwnSquadrons[0].Units[0].IsPatrolling=true;
            Assert(FieldOperationRules.Check(v,"toggle_squadron_patrol",p)==null,"Native validation should receive the explicit toggle.");
            var unchanged=FieldView();unchanged.Meta.SandboxFrame++;
            unchanged.Military.OwnSquadrons[0].Units[0].IsPatrolling=true;
            var outcome=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,
                new(){ActionType="toggle_squadron_patrol",Parameters=p},new(){Succeeded=true,OrderType="OrderToggleUnitsPatrol"},v,unchanged);
            Assert(outcome.Outcome!=OrderOutcomeKind.Applied,"Unchanged patrol state is not a receipt.");
            p["enabled"]="false";
            Assert(FieldOperationRules.Check(v,"toggle_squadron_patrol",p)==null,"Disable patrol rejected.");
            p.Remove("enabled");
            Assert(FieldOperationRules.Check(v,"toggle_squadron_patrol",p)!=null,"Patrol silently enabled.");
            p["tileIndex"]="1";p["unitGuids"]="71,72";
            Assert(FieldOperationRules.Check(v,"split_squadron",p)==null,"Selected IDs were rejected before native split validation.");
            p["targetSquadronGuid"]="701";
            Assert(FieldOperationRules.Check(v,"merge_squadron",p)==null,"Local movement heuristic replaced native merge validation.");
            v.Military.OwnSquadrons[0].Units[0].MovementRatio=1;
            Assert(FieldOperationRules.Check(v,"merge_squadron",p)==null,"Valid merge rejected.");
            p["tileIndex"]="2";
            Assert(FieldOperationRules.Check(v,"merge_squadron",p)!=null,"Wrong destination.");
        });
        Run("Agent cancellation binds the explicit own army and explored site without guessing a cached job", () =>
        {
            var v=FieldView();
            var p=new Dictionary<string,string>{{"armyGuid","33"},{"tileIndex","2"}};
            Assert(FieldOperationRules.Check(v,"watch_city",p)!=null,"Missing explicit operation state.");
            p["stop"]="false";
            Assert(FieldOperationRules.Check(v,"watch_city",p)==null && FieldOperationRules.Check(v,"disrupt_district",p)==null,
                "A cached unit tag overrode the native action validator.");
            p["stop"]="true";
            Assert(FieldOperationRules.Check(v,"watch_city",p)==null,"An incomplete activity list blocked cancellation.");
            p["armyGuid"]="500";
            Assert(FieldOperationRules.Check(v,"watch_city",p)!=null,"Foreign army.");
            p["armyGuid"]="33";p["tileIndex"]="19";
            Assert(FieldOperationRules.Check(v,"watch_city",p)!=null,"Unexplored cancellation target.");
        });
        Run("Strike preview accepts identifiable center only and never returns cross-seat answers, private defenses or extra cells", () =>
        {
            var v=FieldView();
            int sent=0;
            Action<StrikeAnswer>? change=null;
            ToolProcessOutcome Inspect(string selector="bombard:air_strike:700:71,72:2:0") =>
                LiveStrikePanel.ReadAsync(v,1,127,selector,null,(q,_) =>
                {
                    ++sent;
                    var a=new StrikeAnswer { SandboxFrame=333,
                        Selection=StrikePreviewRules.Select(v,q.Operation,q.Parent,q.Units,q.Tile),
                        Preview=new()
                        {
                            Available=true,IsValid=true,DamageActionType="AirStrike",AttackerEmpireIndex=1,
                            AttackerCombatStrength=12,CenterTileIndex=2,DefenderEmpireIndex=2,
                            Results={new(){TargetEntityType="Army",TileIndex=2,EntityGuid=500,EmpireIndex=2,
                                HealthDamageMinimum=4,HealthDamageMaximum=9}}
                        }};
                    change?.Invoke(a);
                    return Task.FromResult<StrikeAnswer?>(a);
                }, CancellationToken.None).GetAwaiter().GetResult();
            var ok=Inspect();
            Assert(ok.Succeeded && ok.Feedback.Contains("4–9") && ok.AuditedActions.Count==0,"Missing safe preview.");
            foreach (var bad in new[]{"air_strike:701:71:2:0","air_strike:700:71:3:0","air_strike:700:71:1:0",
                "air_strike:700:71:2:10","air_strike:700:71,71:2:0","nuclear_strike:700:71:2:0"})
                Assert(!Inspect("bombard:"+bad).Succeeded,"Bad selector.");
            var count=Inspect("bombard:missile_strike:701:1:2:0");
            Assert(!count.Succeeded && count.ErrorCode=="SelectUnit" && count.Feedback.Contains("[73]") &&
                !count.Feedback.Contains("71, 72"),"A count was accepted as an ID or another roster was shown.");
            int observed=sent;
            v.Military.OwnSquadrons.Single(s=>s.SquadronGuid==701).IsLockedByAirStrike=true;
            Assert(!Inspect("bombard:missile_strike:701:73:2:0").Succeeded && sent==observed+1,
                "An air preview cannot satisfy a missile request and a local lock may not replace the game verdict.");
            observed=sent;
            foreach (var bad in new[]{"air_strike:701:71:2:0","air_strike:700:71:3:0","air_strike:700:71:2:10","air_strike:700:71,71:2:0"})
                Assert(!Inspect("bombard:"+bad).Succeeded,"Out-of-view or wrong-parent selection reached a player.");
            Assert(sent==observed,"Hidden cell or mismatched roster reached the engine.");
            foreach (var mutation in new Action<StrikeAnswer>[] {
                a=>a.Selection.Viewer++,a=>a.Selection.From=1,a=>a.Selection.LoadId="other",
                a=>a.Selection.VisibleTarget="other",a=>a.Preview.Results[0].EntityGuid++,
                a=>a.Preview.AntiAirSources.Add(new(){TileIndex=3}),a=>a.Preview.AntiAirDefenderCombatStrength=0,
                a=>a.Preview.Results[0].HealthDamageMinimum=19,a=>a.Preview.Results[0].EntityName="private",
                a=>a.Preview.Results.Add(new(){TileIndex=3}),a=>a.Preview.FailureFlags="private",a=>a.SandboxFrame=200 })
            {
                change=mutation;
                var r=Inspect();
                Assert(!r.Succeeded && !r.Feedback.Contains("private") && !r.Feedback.Contains("4–9"),"Unsafe preview.");
            }
        });
        Run("Visible district names cannot authorize a different district or a hidden army", () =>
        {
            var v=FieldView();
            var h=v.Map.ExploredHexTiles[1];
            h.TerritoryIndex=7; h.DistrictName="District_Test";
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=7,OwnerEmpireIndex=2});
            var q=StrikePreviewRules.Select(v,"artillery_strike",33,new ulong[]{32},1);
            var r=new BombardResultDto {TargetEntityType="District",TileIndex=1,EmpireIndex=2,ConstructibleDefinitionName=h.DistrictName};
            Assert(q!=null && StrikePreviewRules.MatchesTarget(v,q,r),"Matching district rejected.");
            r.EntityGuid=234;
            Assert(!StrikePreviewRules.MatchesTarget(v,q!,r),"Raw district identifier.");
            r.TargetEntityType="Army";
            Assert(!StrikePreviewRules.MatchesTarget(v,q!,r),"District authorized a second entity.");
            h.VisibilityState="ExploredFogged";
            Assert(!StrikePreviewRules.Current(v,q!),"Expired target.");
        });
        Run("Field receipt does not promote acceptance, a different casualty or a new unrelated mission", () =>
        {
            var v=FieldView();
            var w=FieldView();
            var cmd=new GameActionCommandDto{ActionId="air",ActionType="air_strike",Parameters=StrikePreviewRules.Parameters("air_strike",700,[71],2)};
            var ticket=new GameActionResultDto{Succeeded=true,ActionId="air",ActionType="air_strike",OrderType="OrderCreateAirStrike",
                OrderResponse="Valid",PostOrderResponse="Valid"};
            OrderOutcomeKind Test()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,v,w).Outcome;
            w.Meta.SandboxFrame++;
            w.Military.VisibleForeignArmies.Clear();
            Assert(Test()==OrderOutcomeKind.PendingOrUnverified,"Vanished opponent implied success.");
            var report=new OwnStrikeReport{Viewer=1,AsInitiator=true,Action="AirStrike",OwnFormation=700,TileIndex=2,OwnUnitIds={72}};
            w.Military.OwnStrikeReports.Add(report);
            Assert(Test()==OrderOutcomeKind.PendingOrUnverified,"Different participant.");
            report.OwnUnitIds[0]=71;
            Assert(Test()==OrderOutcomeKind.PendingOrUnverified,"Unbound report.");
            report.SourceReportId=new string('A',64);
            w.Military.ReportAcknowledgements.Add(new(){ReportId=report.SourceReportId,Action="ack_bombardment",Phase="AirStrike",
                OwnParticipationVerified=true,Viewer=1,Turn=v.Meta.Turn,TileIndex=2});
            Assert(Test()==OrderOutcomeKind.Applied,"Own matching report lost.");
            v.Military.OwnStrikeReports.Add(report);
            Assert(Test()!=OrderOutcomeKind.Applied,"Prior report reused.");
        });
        Run("Squadron receipt verifies the exact units at both ends", () =>
        {
            var v=FieldView();
            var w=FieldView();w.Meta.SandboxFrame++;
            var cmd=new GameActionCommandDto { ActionType="merge_squadron",Parameters=new()
                {{"squadronGuid","700"},{"unitGuids","72"},{"targetSquadronGuid","701"},{"tileIndex","1"}}};
            OrderOutcomeKind Test()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,new(){Succeeded=true},v,w).Outcome;
            var from=w.Military.OwnSquadrons[0];var to=w.Military.OwnSquadrons[1];
            to.Units.Add(from.Units[0]);to.UnitCount++;from.Units.RemoveAt(0);from.UnitCount--;
            Assert(Test()!=OrderOutcomeKind.Applied,"Same counts but wrong units.");
            (to.Units[1],from.Units[0])=(from.Units[0],to.Units[1]);
            Assert(Test()==OrderOutcomeKind.Applied,"Exact transfer not verified.");
            cmd.ActionType="split_squadron";cmd.Parameters.Remove("targetSquadronGuid");
            Assert(Test()!=OrderOutcomeKind.Applied,"Existing destination counted as split.");
            w.Military.OwnSquadrons.Add(new() {OwnerEmpireIndex=1,SquadronGuid=799,TileIndex=1,OwnRosterVerified=true,IsLockedByBattle=false,IsLockedByAirStrike=false,UnitCount=1,
                Units={to.Units[1]}});
            to.Units.RemoveAt(1);to.UnitCount--;
            Assert(Test()==OrderOutcomeKind.Applied,"New correctly sized squadron missed.");
        });
        Run("Operations reject a foreign report, patrol state, unit identifier and hidden overtime target", () =>
        {
            var v=FieldView();
            var a=v.Military.VisibleForeignArmies[0];
            var tiles=new HashSet<int>{0,1,2};
            Assert(PlayerViewBoundary.HasSafeOperations(v,tiles),"Baseline.");
            a.Units.Add(new(){UnitGuid=78});
            Assert(!PlayerViewBoundary.HasSafeOperations(v,tiles),"Foreign unit handle.");
            a.Units[0].UnitGuid=0;a.Units[0].Operations=new(){FlightState="Idle"};
            Assert(!PlayerViewBoundary.HasSafeOperations(v,tiles),"Foreign operation state.");
            a.Units.Clear();
            v.Military.OwnStrikeReports.Add(new(){Viewer=2,TileIndex=2,Action="AirStrike"});
            v.Military.ActiveInfiltrations.Add(new(){ArmyEmpireIndex=2,TileIndex=3});
            v.Military.ActiveRansacks.Add(new(){ArmyGuid=500,TileIndex=3,ArmyEmpireIndex=2,TargetEmpireIndex=1});
            Assert(!PlayerViewBoundary.HasSafeOperations(v,tiles),"Wrong viewer.");
            BattlefieldVisibility.Project(v);
            Assert(PlayerViewBoundary.HasSafeOperations(v,tiles) && v.Military.ActiveRansacks.Count==0,"Hidden targets retained.");
        });
    }
}
