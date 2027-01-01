using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static EmpireCompleteHumanView TacticalView(int seat = 1)
    {
        var v = new EmpireCompleteHumanView();
        v.Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, GameId = "unit-test", LoadId = "current", BridgeVersion = "0.6.17",
            Turn = 127, SandboxFrame = 332, WorldWidth = 12, WorldHeight = 10, NumberOfMajorEmpires = 4
        };
        int foe = (seat + 1) % 4;
        v.Meta.KnownFameStandings.Add(new() { EmpireIndex = seat, IsSelf = true });
        v.Meta.KnownFameStandings.Add(new() { EmpireIndex = foe });
        v.Map.HexTilesIncluded = true;
        v.Map.TotalWorldTiles = 120;
        v.Map.ExploredTileCount = 4;
        v.Map.VisibleTileCount = 3;
        for (int i = 0; i < 4; i++) v.Map.ExploredHexTiles.Add(new()
        {
            TileIndex = i, Column = i, Row = 0, TerrainType = "Plain", BattleUnitIndex = -1,
            MovementCost = null, BorderDistance = -1, VisibilityState = i == 3 ? "ExploredFogged" : "LiveVisible"
        });
        var b = new BattleCompleteState
        {
            BattleGuid = 99, BattleState = "ContenderRound", IsAmbush=false, CurrentRound = 1, MaximumRoundCount = 3,
            AttackerEmpireIndex = seat, DefenderEmpireIndex = foe, EmpirePlayingIndex = seat,
            ViewerTurn = new() { EmpireIndex = seat, PlayerControlEnabled = true, BattleState = "ContenderRound",
                ViewerRole = "Attacker", ForceAIControl = false, CurrentTurn = 0, VisibleArenaTiles = new() { 0,1,2 } },
            BattleUnits = { new() { EmpireIndex = seat, TileIndex = 0, IsVisibleToViewer = true },
                            new() { EmpireIndex = foe, TileIndex = 2, Column = 2, IsVisibleToViewer = true } },
            Report = new() { Available = true, RoundCount = 1, AttackerEmpireIndex = seat, DefenderEmpireIndex = foe,
                Units = { new() { EmpireIndex = seat, UnitGuid = 44, BattleUnitGuid = 88, TileIndex = 0, Column = 0, Row = 0,
                    BattleUnitState = "Deployed", IsVisibleToViewer = true, CanMove = true, CanAttack = true, DefinitionName = "test",
                    ViewerTurn = new() { IsDeployedAndIdle = true, IsTurnFinished = false } },
                    new() { EmpireIndex = foe, TileIndex = 2, Column = 2, Row = 0, IsVisibleToViewer = true, BattleUnitState = "Deployed", DefinitionName = "target" } } }
        };
        v.Military.ActiveBattles.Add(b);
        return v;
    }

    private static void RunTacticalPlayerTests(Action<string,Action> Run)
    {
        Cursor11Tests(Run);RunR290ReserveTests(Run);
        RunDeploymentMenu311Tests(Run); RunDeploymentWake311Tests(Run); RunChoiceScope311Tests(Run);
        Run("Manual advice follows live player input and cannot invent battle work in peacetime",()=>
        {
            var v=TacticalView(1);v.Meta.IsAlive=true;v.Meta.BridgeVersion=ArenaRelease.Current;
            var b=v.Military.ActiveBattles.Single();var t=b.ViewerTurn;
            t.RequireManualBattles=true;t.OwnContenderVerified=true;t.OwnGroupRole="Attacker";
            string Notice()=>EmpireTurnToolSession.ManualInputNotice(v,1,127,true);
            Assert(Notice().Contains("battle:99") && Notice().Contains("phase=ContenderRound") && Notice().Contains("end_round"),
                "Own actionable phase was not identified.");
            Assert(EmpireTurnToolSession.ManualInputNotice(v,2,127,true)=="" &&
                EmpireTurnToolSession.ManualInputNotice(v,1,126,true)=="" &&
                EmpireTurnToolSession.ManualInputNotice(v,1,127,false)=="","Other seat, turn or policy leaked.");
            b.EmpirePlayingIndex=2;Assert(Notice()=="","Opponent's turn presented as ours.");
            b.BattleState=t.BattleState="Deployment";t.DeploymentReady=false;
            Assert(Notice().Contains("end_deployment") && !Notice().Contains("end_round"),"Deployment misidentified.");
            t.DeploymentReady=true;Assert(Notice()=="","Completed deployment repeated.");
            t.DeploymentReady=false;t.OwnContenderVerified=false;Assert(Notice()=="","Unknown participation asserted.");
            t.OwnContenderVerified=true;v.UnavailableSections.Add("Domain9.Military");Assert(Notice()=="","Partial state misread.");
            v.UnavailableSections.Clear();v.Military.ActiveBattles.Clear();
            Assert(Notice()=="","Configuration fabricated a live battle.");
        });
        RunManualBattleWindow19Tests(Run);
        Run("Sortie labels use current tactical leaders and retain native group membership",()=>
        {
            var v=TacticalView(0);
            var b=v.Military.ActiveBattles[0];
            b.ViewerTurn.OwnGroupRole="Defender";
            b.Report.Attacker=new(){LeaderEmpireIndex=1};
            b.Report.Defender=new(){LeaderEmpireIndex=0};
            b.Report.Units[1].VisibleGroupRole="Attacker";
            string Panel()=>EnginePanelInspector.InspectPanel(v,"military","battle:99");
            var p=Panel();
            Assert(p.Contains("OwnRole=Attacker") && p.Contains("OwnGroup=Defender") &&
                p.Contains("Your group is currently Attacker") && p.Contains("Original group=Attacker, current side=Defender") &&
                p.Contains("ActingSide=own"),p);
            b.Report.Attacker.LeaderEmpireIndex=3;
            p=Panel();
            Assert(!p.Contains("Your group is currently") && !p.Contains("current side=") && !p.Contains("E3"),p);
            b.BattleState=b.ViewerTurn.BattleState="WaitingSandboxTurnBegin";
            Assert(!Panel().Contains("ActingSide="),"Stale action owner shown outside the tactical round.");
        });
        Run("Reordering reserves requires a complete own queue, 1-based destination and fresh provenance",()=>
        {
            static EmpireCompleteHumanView WithQueue()
            {
                var view=TacticalView();
                var b=view.Military.ActiveBattles[0];
                var q=new ReserveQueue{EntryAvailable=true};
                b.ViewerTurn.OwnReserves.Add(q);
                foreach (ulong id in new ulong[]{101,102,103})
                {
                    q.Units.Add(id);q.Reorderable.Add(id);
                    b.Report.Units.Add(new(){BattleUnitGuid=id,UnitGuid=id+50,EmpireIndex=1,IsVisibleToViewer=true,
                        IsUndeployed=true,BattleUnitState="Reserve",ViewerTurn=new()});
                }
                return view;
            }
            var v=WithQueue();var z=WithQueue();
            var b=v.Military.ActiveBattles.Single();
            var queue=b.ViewerTurn.OwnReserves.Single();
            Assert(ReserveQueueChecks.Valid(b,1) && !ReserveQueueChecks.Valid(b,2),"Another player can read the queue.");
            Assert(BattleObservation.Describe(v,99,103,-1)?.Contains("position 3/3")==true,"Reserve cursor loops.");
            Assert(TacticalRules.Select(v,99,101,-1,TacticalRules.Deploy)!=null,"Entry missing.");
            queue.EntryAvailable=false;
            Assert(TacticalRules.Select(v,99,101,-1,TacticalRules.Deploy)==null,"Blocked deployment offered.");
            foreach(int slot in new int[]{-1,0,3,4})
                Assert(TacticalRules.Select(v,99,103,-1,TacticalRules.Reorder,slot)==null,"Invalid reorder.");
            var actor=TacticalRules.Select(v,99,103,-1,TacticalRules.Reorder,1);
            var cmd=new GameActionCommandDto{ActionType="battle_tactical",Parameters=TacticalRules.Bind(actor,TacticalRules.Reorder)};
            var tick=new GameActionResultDto{Succeeded=true,OrderResponse="Valid",OrderType="OrderBattleChangeReserveUnitOrder"};
            z.Meta.SandboxFrame++;
            var fresh=z.Military.ActiveBattles[0].ViewerTurn.OwnReserves[0];
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,tick,v,z).Outcome==OrderOutcomeKind.Applied;
            Assert(!Applied(),"Receipt before the queue moved.");
            fresh.Units=new(){103,101,102};Assert(Applied(),"Ordered movement not recognized.");
            Assert(TacticalRules.Resolve(z,cmd.Parameters)==null,"Replayed stale queue.");
            fresh.Units=new(){103,102,101};Assert(!Applied(),"Wrong order accepted.");
            fresh.Units.Add(88);Assert(!ReserveQueueChecks.Valid(z.Military.ActiveBattles.Single(),1),"Active unit in reserve.");
            queue.Units.Add(101);
            BattlefieldVisibility.Project(v);
            Assert(b.ViewerTurn.OwnReserves.Count==0,"Ambiguous queue exposed.");
        });
        Run("Player battle menus only query a known enemy and a currently selectable own actor",()=>
        {
            var v=TacticalView();
            int reads=0;
            ToolProcessOutcome Read(string key,string? page=null,bool stale=false)=>
                LiveBattleCellPanel.ReadAsync(v,1,127,key,page,(q,_)=>{
                    reads++;
                    Assert(q.Viewer==1 && q.Unit==88 && q.To==2 && q.Target.StartsWith("visible:"),"Wrong pair.");
                    return Task.FromResult<BattleCellResult?>(new(){Selection=q,Succeeded=true,
                        Action=TacticalRules.Attack,SandboxFrame=stale?23:333});
                },CancellationToken.None).GetAwaiter().GetResult();
            var actors=Read("battle:99:attacks:2:0");
            Assert(actors.Succeeded && actors.AuditedActions.Count==0 && actors.Feedback.Contains("88 → (2,0) attack_unit"),
                "Legal cursor missing from known contact.");
            Assert(Read("battle:99:unit:88:targets").Succeeded && reads==2,"Own unit menu failed.");
            Assert(!Read("battle:99:attacks:3:0").Succeeded && !Read("battle:99:unit:999:targets").Succeeded &&
                !Read("battle:99:attacks:2:0","2").Succeeded && !Read("battle:99:attacks:2:0","-1").Succeeded &&
                !Read("battle:99:attacks:2:10").Succeeded && reads==2,"Invalid selection reached the engine.");
            Assert(!Read("battle:99:unit:88:targets",null,true).Succeeded && reads==3,"Accepted stale menu.");
            v.Military.ActiveBattles.Single().EmpirePlayingIndex=2;
            Assert(!Read("battle:99:unit:88:targets").Succeeded && reads==3,"Out-of-phase search.");
        });
        Run("One battle preview page starts only its own visible cursors, orders replies by selection and retains no cache",()=>
        {
            var v=TacticalView();
            var b=v.Military.ActiveBattles.Single();
            foreach (ulong id in new ulong[]{96,95,94,93,92,90,89,91})
            {
                int tile=(int)id-85;
                b.Report.Units.Add(new(){BattleUnitGuid=id,UnitGuid=id+50,EmpireIndex=1,IsVisibleToViewer=true,
                    TileIndex=tile,Column=tile,Row=0,BattleUnitState="Deployed",CanAttack=true,
                    ViewerTurn=new(){IsDeployedAndIdle=true,IsTurnFinished=false}});
            }
            var pending=new List<(BattleCellRequest q,TaskCompletionSource<BattleCellResult?> ticket)>();
            Task<ToolProcessOutcome> Read(string? page=null,CancellationToken ct=default)=>
                LiveBattleCellPanel.ReadAsync(v,1,v.Meta.Turn,"battle:99:attacks:2:0",page,(q,_)=>{
                    var ticket=new TaskCompletionSource<BattleCellResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
                    pending.Add((q,ticket));
                    return ticket.Task;
                },ct);
            var first=Read();
            Assert(!first.IsCompleted && pending.Select(r=>r.q.Unit).SequenceEqual(new ulong[]{88,89,90,91,92,93,94,95}) &&
                pending.All(r=>r.q.Viewer==1 && r.q.To==2 && r.q.LoadId==v.Meta.LoadId && r.q.Round==b.CurrentRound),
                "Page was serialized or inspected an off-page or unrelated selection.");
            foreach (var (q,ticket) in pending.AsEnumerable().Reverse())
                ticket.SetResult(new(){Succeeded=true,Selection=q.Unit==89 ? pending[0].q : q,
                    SandboxFrame=q.Unit==90 ? 331 : 333,Action=TacticalRules.Attack});
            var page=first.GetAwaiter().GetResult();
            Assert(page.Succeeded && page.AuditedActions.Count==0 &&
                page.Feedback.Contains("88 → (2,0) attack_unit") && page.Feedback.Contains("91 → (2,0) attack_unit") &&
                page.Feedback.Contains("89 → (2,0) unconfirmed") && page.Feedback.Contains("90 → (2,0) unconfirmed") &&
                page.Feedback.IndexOf("88 →",StringComparison.Ordinal)<page.Feedback.IndexOf("91 →",StringComparison.Ordinal) &&
                !page.Feedback.Contains("96 →") && page.Feedback.Contains("page=2"),page.Feedback);
            pending.Clear();
            v.Meta.SandboxFrame++;
            b.CurrentRound=b.Report.RoundCount=2;
            var second=Read("2");
            var last=pending.Single();
            Assert(last.q.Unit==96 && last.q.Round==2,"Stale selection or prefetch.");
            last.ticket.SetResult(new(){Succeeded=true,Selection=last.q,Action=TacticalRules.Attack,SandboxFrame=334});
            Assert(second.GetAwaiter().GetResult().Succeeded,"Second page missing.");
            pending.Clear();
            using var cancellation=new CancellationTokenSource();
            cancellation.Cancel();
            try { Read(ct:cancellation.Token).GetAwaiter().GetResult();throw new Exception("Canceled preview succeeded."); }
            catch (OperationCanceledException) { }
            b.ViewerTurn.VisibleArenaTiles.Remove(2);
            Assert(!Read().GetAwaiter().GetResult().Succeeded && pending.Count==0,"Old page escaped after loss of sight.");
        });
        Run("Read-only battle audit compares both schedules, rejects stale equivalence and omits raw observations",()=>
        {
            var options=BattleReadAudit.Options.Parse(["--battle","99","--seat","1"]);
            foreach (string[] bad in new[]{
                new[]{"--battle","99","--seat","1","--x","2"},new[]{"--battle","99","--seat","1","--seat","2"},
                new[]{"--battle","0","--seat","1"},new[]{"--battle","99","--seat","1","--unit","88","--x","1","--y","2"}})
            {
                try{BattleReadAudit.Options.Parse(bad);throw new Exception("Invalid scope.");}
                catch (ArgumentException) { }
            }
            foreach (string mode in new[]{"same","changed","hidden","stale","turn"})
            {
                int captures=0, probes=0;
                Task<EmpireCompleteHumanView?> Capture(CancellationToken ct)
                {
                    var v=TacticalView();
                    v.Meta.SandboxFrame=332+(captures++*3);
                    v.Meta.EmpireName="PrivateName";
                    if (mode=="hidden" && captures==2)v.Military.ActiveBattles.Single().ViewerTurn.VisibleArenaTiles.Remove(2);
                    if (mode=="turn" && captures==3)v.Meta.Turn++;
                    return Task.FromResult<EmpireCompleteHumanView?>(v);
                }
                Task<BattleCellResult?> Inspect(BattleCellRequest q,CancellationToken ct)
                {
                    Assert(q.Viewer==1 && q.Unit==88 && q.To==2 && q.BattleGuid==99,"Wrong audit pair.");
                    probes++;
                    return Task.FromResult<BattleCellResult?>(new(){Selection=q,Succeeded=true,Action=TacticalRules.Attack,
                        SandboxFrame=probes==1?333:mode=="stale"?334:336,Ranged=probes==2 && mode=="changed"});
                }
                using var output=new StringWriter();
                int code=BattleReadAudit.CompareAsync(options,Capture,Inspect,output,CancellationToken.None).GetAwaiter().GetResult();
                var json=output.ToString();
                var report=System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(json);
                Assert((code==0)==(mode=="same") && report.GetProperty("equivalent").GetBoolean()==(mode=="same") &&
                    probes==(mode=="hidden"?1:2) && !json.Contains("PrivateName") && !json.Contains("unit-test") &&
                    !json.Contains("Selection") && report.GetProperty("orders").GetInt32()==0,json);
                if (mode=="same")
                    Assert(report.GetProperty("sequential").GetProperty("verified").GetInt32()==1 &&
                        report.GetProperty("parallel").GetProperty("frames")[0].GetInt32()==336,json);
            }
        });

        Run("A verified negative cursor preview is read-only and tied to the unit, battle, load and visible target",()=>
        {
            var v=TacticalView();
            ToolProcessOutcome Read(string reason,int lag=0)=>LiveBattleCellPanel.ReadAsync(v,1,127,"battle:99:unit:88:2:0",null,
                (q,_)=>Task.FromResult<BattleCellResult?>(new(){ActorRestriction=reason,Selection=q,
                    SandboxFrame=v.Meta.SandboxFrame-lag}),CancellationToken.None).GetAwaiter().GetResult();
            var blocked=Read("NeedToMoveFirst");
            Assert(blocked.Succeeded && blocked.AuditedActions.Count==0 && blocked.Feedback.Contains("separate movement"),
                "Known negative cursor outcome lost.");
            Assert(!Read("NeedToMoveFirst",1).Succeeded && !Read("SecretBlocker").Succeeded &&
                !Read("SecretBlocker").Feedback.Contains("SecretBlocker"),"Hidden or stale reason exposed.");
        });
        Run("Visible district actions require a breach unit, known owner, intact visible wall, and no occupant",()=>
        {
            var v=TacticalView();
            var b=v.Military.ActiveBattles.Single();
            b.Report.Units[0].ViewerTurn.IsBreachUnit=true;
            var h=v.Map.ExploredHexTiles[1];h.DistrictName="visible";h.TerritoryIndex=12;
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=12,OwnerEmpireIndex=2});
            var wall=new VisibleFortification{EmpireIndex=2,TileIndex=1,HealthRatio=.5f};
            b.ViewerTurn.VisibleFortifications.Add(wall);
            BattleCellRequest? Target()=>TacticalRules.Select(v,99,88,1,TacticalRules.Breach);
            var q=Target();
            Assert(q?.Target=="fort:2" && TacticalRules.Resolve(v,TacticalRules.Bind(q,TacticalRules.Breach))!=null,
                "Visible district inaccessible.");
            Assert(TacticalRules.Select(v,99,88,1,TacticalRules.Attack)==null &&
                TacticalRules.Select(v,99,88,2,TacticalRules.Breach)==null,"Unit and wall are different targets.");
            b.Report.Units[0].ViewerTurn.IsBreachUnit=false;Assert(Target()==null,"Wrong actor.");
            b.Report.Units[0].ViewerTurn.IsBreachUnit=true;wall.HealthRatio=0;
            Assert(Target()==null,"Ruins accepted.");wall.HealthRatio=1;wall.EmpireIndex=1;
            Assert(Target()==null,"Ally accepted.");wall.EmpireIndex=2;
            h.VisibilityState="ExploredFogged";
            Assert(Target()==null && !BattleScope.IsSafe(v,new(){0,1,2}),"Fogged wall was targetable.");
            BattlefieldVisibility.Project(v);
            Assert(b.ViewerTurn.VisibleFortifications.Count==0,"Hidden health leaked.");
        });
        Run("End unit can be proven by its own UnitEndTurn event across a round reset",()=>
        {
            var v=TacticalView();var z=TacticalView();
            var before=v.Military.ActiveBattles.Single().Report.Units[0];
            var after=z.Military.ActiveBattles.Single().Report.Units[0];
            before.ViewerTurn.EndUnitOrderCount=1;
            var q=TacticalRules.Select(v,99,88,-1,TacticalRules.EndUnit);
            var cmd=new GameActionCommandDto{ActionType="battle_tactical",Parameters=TacticalRules.Bind(q,TacticalRules.EndUnit)};
            var ticket=new GameActionResultDto{Succeeded=true,OrderType="OrderBattleEndUnitRound",OrderResponse="Valid",PostOrderResponse="Valid"};
            z.Meta.SandboxFrame++;z.Military.ActiveBattles[0].CurrentRound++;
            bool Done()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,v,z).Outcome==OrderOutcomeKind.Applied;
            Assert(!Done(),"Round advance alone became a receipt.");
            after.ViewerTurn.EndUnitOrderCount=2;Assert(Done(),"Own event missed.");
            after.ViewerTurn.EndUnitOrderCount=3;Assert(!Done(),"Two events are ambiguous.");
            after.ViewerTurn.EndUnitOrderCount=2;after.UnitGuid++;Assert(!Done(),"Other actor.");
        });
        Run("Mid-battle withdrawal is verified only by the acting side's live result",()=>
        {
            var v=TacticalView();var z=TacticalView();
            var b=v.Military.ActiveBattles.Single();var after=z.Military.ActiveBattles.Single().ViewerTurn;
            b.AttackerRetreatFailures="RetreatMidBattleForbiddenInFirstTurn";
            BattleViewerProjection.BindWithdrawalOptions(b, 1, false, false);
            Assert(b.ViewerTurn.CanRetreatNow==false && !BattleActionPolicy.Evaluate(b,1,false).AllowedBattleCommands.Contains("retreat"),
                "Rejected mid-round order offered.");
            b.AttackerRetreatFailures="None";b.ViewerTurn.OwnRetreatInProgress=false;
            BattleViewerProjection.BindWithdrawalOptions(b, 1, true, false);
            var cmd=new GameActionCommandDto{ActionType="retreat_battle",Parameters=new(){{"battleGuid","99"}}};
            var t=new GameActionResultDto{Succeeded=true,OrderType="OrderBattleRetreat",OrderResponse="Valid"};
            z.Meta.SandboxFrame++;
            bool Done()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,t,v,z).Outcome==OrderOutcomeKind.Applied;
            Assert(!Done(),"Assumed retreat.");after.OwnRetreatInProgress=true;Assert(Done(),"Live retreat absent.");
            t.IsTimeout=true;Assert(!Done(),"A timeout gave a result.");
        });
        Run("Ground and air battle supports need a matching own roster and native classification",()=>
        {
            var v=TacticalView();
            var b=v.Military.ActiveBattles.Single();
            v.Military.OwnArmies.Add(new(){OwnerEmpireIndex=1,ArmyGuid=71,TileIndex=1,Units={new(){UnitGuid=81}}});
            v.Military.OwnSquadrons.Add(new(){OwnerEmpireIndex=1,SquadronGuid=72,TileIndex=1,UnitCount=1,
                OwnRosterVerified=true,Units={new(){UnitGuid=82}}});
            b.Report.SupportRosterAvailable=true;
            var air=new BattleExternalSupportDto{EntityGuid=72,EmpireIndex=1,TileIndex=1,IsSquadron=true,SupportType="AirStrike",
                IsVisibleToViewer=true,AttackRange=7,UnitCount=1};
            b.Report.ExternalSupports.Add(new(){EntityGuid=71,EmpireIndex=1,TileIndex=1,SupportType="ArtilleryStrike",
                IsVisibleToViewer=true,AttackRange=5,UnitCount=1});
            b.Report.ExternalSupports.Add(air);
            string Panel()=>EnginePanelInspector.InspectPanel(v,"military","battle:99:support");
            BattlefieldVisibility.Project(v);
            Assert(Panel().Contains("armyId=71") && Panel().Contains("squadronId=72") && Panel().Contains("roster=[82]"),
                "Combined support selector incomplete.");
            Assert(BattleScope.IsSafe(v,new(){0,1,2}),"Valid support not accepted.");
            air.AttackRange=null;
            Assert(BattleScope.IsSafe(v,new(){0,1,2}) && Panel().Contains("squadronId=72 range=unknown, lock=unknown"),
                "Missing range or lock status erased an independently verified own formation.");
            air.AttackRange=0;air.LockedByBattle=false;
            Assert(Panel().Contains("squadronId=72 range=0, lock=False"),"Known range or lock status erased.");
            air.AttackRange=7;
            air.EmpireIndex=2;
            Assert(!BattleScope.IsSafe(v,new(){0,1,2}) && !Panel().Contains("squadronId=72"),"Foreign support exposed.");
            air.EmpireIndex=1;air.SupportType="NuclearStrike";
            Assert(air.MatchesRoster(v.Military,1) && Panel().Contains("NuclearStrike squadronId=72") &&
                !Panel().Contains("bombard:artillery_strike:72"), "Native support kind was replaced with artillery.");
            air.IsSquadron=false;
            Assert(!air.MatchesRoster(v.Military,1),"Wrong formation kind.");
            air.IsSquadron=true;air.SupportType="MissileStrike";air.TileIndex=2;
            Assert(!air.MatchesRoster(v.Military,1),"Stale cell.");
            air.TileIndex=1;v.Military.OwnSquadrons[0].OwnRosterVerified=null;
            BattlefieldVisibility.Project(v);
            Assert(b.Report.ExternalSupports.Count==1 && b.Report.SupportRosterComplete==false &&
                Panel().Contains("Partial support") && Panel().Contains("armyId=71") && !Panel().Contains("squadronId=72"),
                "Losing one roster must preserve independently verified formations.");
            b.Report.ExternalSupports.Clear();
            b.Report.SupportRosterComplete=null;
            Assert(!Panel().Contains("No supporting") && EnginePanelInspector.FormatBattleReportPromptSuffix(b,1)
                .Contains("OwnSupports=Incomplete"),"Unknown support roster became a known empty list.");
            b.Report.SupportRosterComplete=true;
            Assert(Panel().Contains("No supporting"),"Known empty list shown as unavailable.");
        });
        Run("T420 own position and confirmation lookups are read-only and never simulate a move",()=>
        {
            var v=TacticalView();var b=v.Military.ActiveBattles[0];
            ToolProcessOutcome Check(string selector)=>LiveBattleCellPanel.ReadAsync(v,1,127,selector,null,
                (_,_)=>throw new InvalidOperationException("Unexpected engine request"),CancellationToken.None).GetAwaiter().GetResult();
            var here=Check("battle:99:unit:88:0:0");
            Assert(here.Succeeded && here.Feedback.Contains("current cell") && here.AuditedActions.Count==0,
                "Position lookup became an order.");
            b.BattleState=b.ViewerTurn.BattleState="Confirmation";b.AttackerConfirmationReady=true;
            var wait=Check("battle:99:unit:88:1:0");
            Assert(wait.Succeeded && wait.Feedback.Contains("already confirmed") && !wait.Feedback.Contains("move_unit") &&
                !Check("battle:99:unit:88:3:0").Succeeded && !Check("battle:99:unit:44:1:0").Succeeded,
                "Waiting inspection exposed a fogged destination, foreign unit or command.");
            b.ViewerTurn.EmpireIndex=2;
            Assert(!Check("battle:99:unit:88").Succeeded,"Viewer mismatch.");
        });
        Run("T341 a resolving participant sees validated battle contacts without gaining an order or world vision",()=>
        {
            var v=TacticalView(3);var b=v.Military.ActiveBattles.Single();b.ArenaSize=5;
            b.BattleState=b.ViewerTurn.BattleState=BattleActionPolicy.StateContenderRoundAcknowledge;
            b.Report.SimulationBattleState=b.BattleState;
            b.ViewerTurn.OwnContenderVerified=true;b.ViewerTurn.OwnGroupRole="Attacker";
            b.ViewerTurn.BattleSightOnly.Add(3);
            var enemy=b.BattleUnits.Single(x=>x.EmpireIndex!=3);
            enemy.Column=enemy.TileIndex=3;enemy.State="Deployed";enemy.DefinitionName="Enemy";enemy.BattleSightOnly=true;
            var row=b.Report.Units.Single(x=>x.EmpireIndex!=3);
            row.Column=row.TileIndex=3;row.DefinitionName="Enemy";row.UnitGuid=456;
            BattlefieldVisibility.Project(v);
            Assert(b.Report.Units.Count==2 && row.UnitGuid==0 && BattleScope.IsSafe(v,[0,1,2]) &&
                FieldOperationRules.Visible(v,3)==null && !TacticalRules.IsOurPhase(b,3) &&
                !TacticalRules.LiveCell(v,b,3),"Battlefield visibility changed player controls or world vision.");
            b.BattleState=b.ViewerTurn.BattleState="Deployment";
            BattlefieldVisibility.Project(v);
            Assert(b.Report.Units.All(u=>u.EmpireIndex==3) && b.BattleUnits.All(u=>u.EmpireIndex==3),
                "Opponent deployment was retained.");
        });

        Run("Battle action palette retains the participant's active phase for each seat, never a bystander", () =>
        {
            for (int seat=0; seat<4; seat++)
            {
                var v = TacticalView(seat);
                var b = v.Military.ActiveBattles.Single();
                Assert(TacticalRules.IsOurPhase(b, seat) && !TacticalRules.IsOurPhase(b, (seat+1)%4), "Wrong acting seat.");
                Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("battle_command",v).IsAvailable, "Tool hidden.");
                var panel = EnginePanelInspector.InspectPanel(v,"military","battle:99");
                Assert(panel.Contains("move_unit") && panel.Contains("battleUnitId=88") && panel.Contains("Visible arena") &&
                    !panel.Contains("3/Plain"), "Missing tactical view or fog leakage.");
                b.EmpirePlayingIndex = (seat+1)%4;
                Assert(!TacticalRules.IsOurPhase(b,seat) && !MandatoryDecisionService.BattleRequiresViewerCommandNow(v,b), "Must wait for opponent.");
                b.EmpirePlayingIndex = seat;
                b.ViewerTurn.ForceAIControl = true;
                Assert(!TacticalRules.IsOurPhase(b,seat), "Explicit delegation ignored.");
            }
        });

        Run("Battle tactical selection keeps tile zero, parent, load and phase, declines hidden or ambiguous candidates", () =>
        {
            var v = TacticalView();
            var b = v.Military.ActiveBattles.Single();
            var move = TacticalRules.Select(v,99,88,1,TacticalRules.Move);
            Assert(move?.From == 0 && TacticalRules.Select(v,99,88,2,TacticalRules.Attack) != null, "Tile zero or visible target lost.");
            Assert(TacticalRules.Select(v,99,44,1,TacticalRules.Move) == null &&
                TacticalRules.Select(v,99,88,2,TacticalRules.Move) == null &&
                TacticalRules.Select(v,99,88,1,TacticalRules.Attack) == null, "Wrong type of selector.");
            b.ViewerTurn.VisibleArenaTiles.Add(3);
            Assert(TacticalRules.Select(v,99,88,3,TacticalRules.Move) == null, "Fogged target leaked.");
            var args = TacticalRules.Bind(move!,TacticalRules.Move);
            Assert(TacticalRules.Resolve(v,args) != null, "Lost request binding.");
            b.CurrentRound++;
            Assert(TacticalRules.Resolve(v,args) == null, "Stale round.");
            b.CurrentRound--;
            b.Report.Units.Add(b.Report.Units[0]);
            Assert(TacticalRules.Resolve(v,args) == null, "Duplicate actor.");
            b.Report.Units.RemoveAt(2);
            v.Meta.LoadId = "reloaded";
            Assert(!TacticalRules.Same(move!,TacticalRules.Select(v,99,88,1,"inspect")), "Load crossed.");
        });

        Run("Battle cursor mismatched replies cannot leak a path, a hidden reachable cell or a different action", () =>
        {
            var v = TacticalView();
            var q = TacticalRules.Select(v,99,88,1,"inspect");
            var r = new BattleCellResult { Selection = q, Succeeded = true, Action = "move_unit",
                SandboxFrame = v.Meta.SandboxFrame, Path = new(){0,1} };
            Assert(TacticalRules.SafeAnswer(v,q,r), "Valid cursor rejected.");
            foreach (var bad in new[] { "attack_unit", "swap_units", "move_attack", "instant" })
            {
                r.Action = bad;
                Assert(!TacticalRules.SafeAnswer(v,q,r), "Incompatible cursor result.");
            }
            r.Action = "move_unit"; r.Path.Insert(1,3);
            Assert(!TacticalRules.SafeAnswer(v,q,r), "Hidden path.");
            r.Path.RemoveAt(1); r.Reachable.Add(3);
            Assert(!TacticalRules.SafeAnswer(v,q,r), "Hidden destination.");
            r.Reachable.Clear(); r.SandboxFrame--;
            Assert(!TacticalRules.SafeAnswer(v,q,r), "Old frame.");
        });

        Run("Preview uses a fixed player selection, emits no order, never probes arbitrary battle IDs", () =>
        {
            var v = TacticalView();
            int count = 0;
            ToolProcessOutcome Inspect(string selector) => LiveBattleCellPanel.ReadAsync(v,1,127,selector,null,
                (q,_) =>
                {
                    count++;
                    Assert(q.Viewer == 1 && q.Unit == 88 && q.BattleGuid == 99, "Wrong player selection.");
                    return Task.FromResult<BattleCellResult?>(new() { Selection = q, SandboxFrame = 333, Succeeded = true,
                        Action = q.To == -1 ? "" : "move_unit", Reachable = q.To == -1 ? new(){1} : new(), Path = q.To == -1 ? new() : new(){1} });
                },CancellationToken.None).GetAwaiter().GetResult();
            var ok=Inspect("battle:99:unit:88:1:0");
            Assert(ok.Succeeded && ok.AuditedActions.Count == 0 && ok.Feedback.Contains("move_unit") &&
                Inspect("battle:99:unit:88").Succeeded, "Valid inspection lost.");
            foreach (var selector in new[]{"battle:98:unit:88","battle:99:unit:44","battle:99:unit:88:3:0",
                "battle:99:unit:88:1","battle:99:unit:88:-1:0","battle:99:unit:88:13:0"})
                Assert(!Inspect(selector).Succeeded, "Invalid selector.");
            Assert(count==2,"Unlisted target reached bridge.");
        });

        Run("Battle translator refuses typos and missing operations, validates deployment and round selectors", () =>
        {
            var v = TacticalView();
            var b = v.Military.ActiveBattles.Single();
            GameActionCommandDto? Cmd(string op, string uid="", int x=-1)
            {
                var args = new Dictionary<string,string> { ["battleId"]="99", ["action"]=op };
                if (uid!="")args["battleUnitId"]=uid;
                if (x!=-1){args["x"]=x.ToString();args["y"]="0";}
                return SimulationOrderToolHandler.TranslateToBridgeCommand("id","battle_command",args,v).Cmd;
            }
            Assert(Cmd("") == null && Cmd("automatic") == null && Cmd("ai")==null && Cmd("auto_deploy")==null, "Silent AI delegation.");
            Assert(Cmd("end_round","88")==null && Cmd("end_unit","88",1)==null && Cmd("move_unit","88",1)?.ActionType=="battle_tactical",
                "Unused parameters or missing valid move.");
            Assert(Cmd("attack_unit","88",2)!=null && Cmd("move_attack","88",2)!=null, "Visible attack refused.");
            b.BattleState=b.ViewerTurn.BattleState="Deployment";
            b.ViewerTurn.DeploymentReady=false;
            b.ViewerTurn.ViewerDeploymentTiles=new(){0};
            Assert(Cmd("end_round")==null && Cmd("end_deployment")!=null && Cmd("attack_unit","88",2)==null &&
                Cmd("move_unit","88",1)==null,"Deployment gates.");
            b.ViewerTurn.ViewerDeploymentTiles.Add(1);
            Assert(Cmd("move_unit","88",1)!=null,"Valid reposition rejected.");
            b.ViewerTurn.DeploymentReady=true;
            Assert(Cmd("end_deployment")==null,"Deployment double-submit.");
        });

        Run("World battle and siege controls never expose forced resolution or count a repeated confirmation", () =>
        {
            var v = TacticalView();
            var b=v.Military.ActiveBattles.Single();
            b.BattleState=b.ViewerTurn.BattleState="Confirmation";
            b.CanHumanInstantResolve=true;
            Assert(!BattleActionPolicy.Evaluate(b,1,true).AllowedBattleCommands.Contains("instant"),"Unknown confirmation state became actionable.");
            b.ViewerTurn.OwnContenderVerified=true;b.ViewerTurn.OwnGroupRole="Attacker";
            b.ViewerTurn.OwnConfirmationReady=false;b.Report.CanHumanInstantResolve=true;
            b.AttackerConfirmationReady=false;b.ViewerTurn.CanRequestInstantResolveNow=true;
            b.ViewerTurn.CanConfirmNow=true;
            Assert(BattleActionPolicy.Evaluate(b,1,true).AllowedBattleCommands.Contains("instant"),"Seat's preference missing.");
            b.ViewerTurn.OwnConfirmationReady=b.AttackerConfirmationReady=true;
            var decision=BattleActionPolicy.Evaluate(b,1,true);
            Assert(!decision.AllowedBattleCommands.Contains("instant") && !decision.AllowedBattleCommands.Contains("confirm"),"Double confirmation.");
            b.BattleState=b.ViewerTurn.BattleState="Siege";
            b.ViewerTurn.WantsToContinueSiege=false;
            b.ViewerTurn.CanContinueSiegeNow=true;b.ViewerTurn.CanAbandonSiegeNow=true;
            var s=new SiegeSummaryDto { SiegeGuid=100, WaitingForBesiegerFirstAction=true,
                BattleGuid=99, BesiegerEmpireIndex=1, DefenderEmpireIndex=2,
                ViewerRole="Besieger", CanLaunchAssault=true, CanLaunchSortie=true };
            var opts=BattleActionPolicy.ForActiveSiege(s,b,1).AllowedSiegeCommands;
            Assert(opts.Contains("continue") && opts.Contains("assault") && !opts.Contains("sortie"), "Siege role confusion.");
            b.ViewerTurn.WantsToContinueSiege=true;
            Assert(!BattleActionPolicy.ForActiveSiege(s,b,1).AllowedSiegeCommands.Contains("continue"), "Double siege continuation.");
            b.BattleState=b.ViewerTurn.BattleState="SiegeContinued";
            Assert(BattleActionPolicy.ForActiveSiege(s,b,1).AllowedSiegeCommands.Count==0,"Passive siege offered another command.");
        });

        Run("T273 visible capture points carry no originator and cannot authorize a hidden identity", () =>
        {
            var v=TacticalView();
            BattlefieldVisibility.Project(v);
            var turn=v.Military.ActiveBattles.Single().ViewerTurn;
            var point=new BattleCapturePointDto { TileIndex=1,Column=1,Row=0,IsVisibleToViewer=true,
                OwnerEmpireIndex=v.Meta.EmpireIndex };
            turn.VisibleCapturePoints.Add(point);
            bool Valid()=>BattleScope.IsSafe(v,[0,1,2]);
            Assert(Valid(),"A visible capture point with no originator was rejected.");
            point.OriginatorGuid=77;
            Assert(!Valid(),"Capture point originator ID leaked.");
            point.OriginatorGuid=null;
            point.OriginatorEmpireIndex=0;
            Assert(!Valid(),"Capture point originator seat zero leaked.");
            point.OriginatorEmpireIndex=null;
            point.TileIndex=3;point.Column=3;
            Assert(!Valid(),"A capture point outside sight was accepted.");
        });

        Run("Battle projection removes non-visible anchors, support plans, structural indices and foreign unit handles", () =>
        {
            var v=TacticalView();
            var b=v.Military.ActiveBattles.Single();
            b.ViewerBattleSlot=18; b.DefenderMainArmyGuid=400; b.DefenderConfirmationReady=true;
            b.Report.DefenderTileIndex=3; b.Report.Defender=new(){LeaderEmpireIndex=2,ArmyGuid=400};
            b.Report.BattleActionCount=302;
            b.Report.Units[1].UnitGuid=100;
            b.Report.Units[1].BattleUnitGuid=81;
            b.Report.Units[1].ArmyGuid=400;
            b.Report.ExternalSupports.Add(new(){EntityGuid=500,EmpireIndex=2,TileIndex=2});
            b.ViewerTurn.VisibleArenaTiles.Add(3);
            b.ViewerTurn.VisibleCapturePoints.Add(new(){TileIndex=3,Column=3,Row=0,IsVisibleToViewer=true});
            var live=new HashSet<int>{0,1,2};
            Assert(!BattleScope.IsSafe(v,live),"Host accepted hidden report coordinates.");
            BattlefieldVisibility.Project(v);
            Assert(b.ViewerBattleSlot==0 && b.DefenderMainArmyGuid==0 && b.DefenderConfirmationReady==null &&
                b.Report.DefenderTileIndex==-1 && b.Report.Defender.ArmyGuid==0 && b.Report.BattleActionCount==null &&
                b.Report.ExternalSupports.Count==0 && b.Report.Units[1].UnitGuid==0 && b.Report.Units[1].BattleUnitGuid==0 &&
                b.Report.Units[0].BattleUnitGuid==88 && b.ViewerTurn.VisibleCapturePoints.Count==0 &&
                BattleScope.IsSafe(v,live),"Projected view failed host check.");
            b.Report.Units[1].ViewerTurn=new();
            Assert(!BattleScope.IsSafe(v,live),"Opponent readiness reached the host.");
        });

        Run("A tactical ticket needs the requested unit's own effect, never mere acceptance or a vanished target", () =>
        {
            var v=TacticalView();
            var after=TacticalView();
            var q=TacticalRules.Select(v,99,88,1,"move_unit");
            var cmd=new GameActionCommandDto {ActionId="tp-mv-1",ActionType="battle_tactical",Parameters=TacticalRules.Bind(q,"move_unit")};
            var ticket=new GameActionResultDto {ActionId="tp-mv-1",ActionType="battle_tactical",OrderType="OrderBattleMove",
                Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            OrderOutcomeKind Check()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,v,after).Outcome;
            after.Meta.SandboxFrame++;
            Assert(Check()==OrderOutcomeKind.PendingOrUnverified,"Accepted was counted as applied.");
            var actor=after.Military.ActiveBattles.Single().Report.Units[0];
            actor.TileIndex=1;
            Assert(Check()==OrderOutcomeKind.Applied,"Move not verified.");
            actor.UnitGuid++;
            Assert(Check()!=OrderOutcomeKind.Applied,"Wrong unit confirmed.");
            after.Military.ActiveBattles.Clear();
            Assert(Check()!=OrderOutcomeKind.Applied,"Missing battle confirmed a move.");
        });

        Run("Manual battle gates match the exact end-phase selector and outstanding result acknowledgement",()=>
        {
            var v=TacticalView();
            var b=v.Military.ActiveBattles.Single();
            var t=b.ViewerTurn;
            t.OwnContenderVerified=true;t.RequireManualBattles=true;
            b.BattleState=t.BattleState="ResultAcknowledge";b.IsFinished=true;
            t.CanAcknowledgeResultNow=true;t.HasAcknowledgedPhase=null;
            bool Lock()=>MandatoryDecisionService.BattleRequiresViewerCommandNow(v,b);
            Assert(!Lock() && !BattleActionPolicy.Evaluate(b,1,false).AllowedBattleCommands.Contains("ack"),
                "Unread acknowledgement created an impossible hard lock.");
            t.HasAcknowledgedPhase=false;Assert(Lock(),"A real pending result was lost.");
            t.HasAcknowledgedPhase=true;Assert(!Lock(),"Repeated result acknowledgement.");
            b.BattleState=t.BattleState="Deployment";b.IsFinished=false;t.DeploymentReady=false;
            foreach(var round in new int?[]{null,-2,-1,0})
            {
                b.CurrentRound=round;
                bool bound=TacticalGuard.Select(v,99,0,-1,TacticalGuard.EndPlacement)!=null;
                Assert(bound==(round>=-1) && Lock()==bound && TacticalRules.IsOurPhase(b,1)==bound,
                    "A deployment cannot be owed if its native round cannot be bound.");
            }
            b.BattleState=t.BattleState="ContenderRound";b.CurrentRound=0;
            b.BattleUnits[0].IsDead=true;
            Assert(Lock() && !MandatoryDecisionService.IsUnsatisfiableParticipantBattle(v,b),
                "An own end_round was simultaneously called an engine-resolved battle.");
            b.EmpirePlayingIndex=7;Assert(!Lock(),"The independent people's combat phase belongs to its native player.");
            b.EmpirePlayingIndex=1;b.AttackerEmpireIndex=7;
            Assert(!Lock(),"An observed non-participant owns no battle input.");
        });
        Run("A second action by an own multi-action unit reopens input without foreign or timing noise",()=>
        {
            var v=TacticalView();var b=v.Military.ActiveBattles.Single();var t=b.ViewerTurn;
            t.OwnContenderVerified=true;t.RequireManualBattles=true;
            var self=b.Report.Units.Single(u=>u.EmpireIndex==1);
            var foe=b.Report.Units.Single(u=>u.EmpireIndex==2);
            string Key()=>MandatoryDecisionService.BuildSameTurnWakeUpSignature(v);
            string key=Key();
            Assert(key.Length>0,"Missing manual seat.");
            v.Meta.SandboxFrame++;t.ConfirmationElapsedSeconds=2;foe.HealthRatio=.1f;
            foe.ViewerTurn=new(){AttackCount=34};b.Report.Units.Reverse();
            Assert(Key()==key,"Enemy action, display order or frame woke this seat.");
            foreach(Action act in new Action[]{()=>self.ViewerTurn.AttackCount=0,()=>self.ViewerTurn.AttackCount++,
                ()=>self.ViewerTurn.MoveAttackCount=1,()=>self.ViewerTurn.EndUnitOrderCount=1,
                ()=>self.ViewerTurn.MovementRatio=.47f,()=>t.OwnRetreatInProgress=true})
            {
                act();
                Assert(Key()!=key,"Verified own progress lost the next response in a live round.");
                key=Key();
            }
            b.AttackerEmpireIndex=5;
            Assert(Key()=="" && TacticalRules.Progress(b,1)=="" && !new BattleProgressWatch(30,90,160).Observe(5,v),
                "Observed foreign battle kept the timer alive.");
        });
        Run("Battle progress extends an active wait only for actual changes, never for an advancing frame", () =>
        {
            var v = TacticalView();
            var watch = new BattleProgressWatch(30,90,160);
            Assert(watch.Observe(10,v) && watch.CanWait(99),"Active battle timeout.");
            v.Meta.SandboxFrame++;
            Assert(!watch.Observe(60,v) && !watch.CanWait(101),"Frame-only extension.");
            var b=v.Military.ActiveBattles.Single();
            string earlier=MandatoryDecisionService.BuildSameTurnWakeUpSignature(v);
            b.CurrentRound++;
            b.Report.RoundCount++;
            Assert(earlier!=MandatoryDecisionService.BuildSameTurnWakeUpSignature(v),"Same battle next round suppressed.");
            Assert(watch.Observe(90,v) && watch.CanWait(159) && !watch.CanWait(160),"Bounded extension.");
        });
    }
}
