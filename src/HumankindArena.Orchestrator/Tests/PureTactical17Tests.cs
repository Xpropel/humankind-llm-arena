using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPureTactical17Tests(Action<string, Action> Run)
    {
        RunBattleHighlights17Tests(Run);

        static ToolProcessOutcome Show(EmpireCompleteHumanView v, string selector, Func<BattleCellRequest,BattleCellResult> read) =>
            LiveBattleCellPanel.ReadAsync(v, v.Meta.EmpireIndex, v.Meta.Turn, selector, null,
                (q,_) => Task.FromResult<BattleCellResult?>(read(q)), CancellationToken.None).GetAwaiter().GetResult();

        Run("T356 map pairs and explicit cursor selectors address identical visible cells",()=>
        {
            var v=TacticalView();
            var seen=new List<BattleCellRequest>();
            BattleCellResult Read(BattleCellRequest q)
            {
                seen.Add(q);
                return new(){Selection=q,Action=TacticalRules.MoveAttack,PenultimateTileIndex=1,
                    Path=new(){0,1,2},Succeeded=true,SandboxFrame=333};
            }
            foreach (var test in new[] {("attacks:2:0","attacks:2,0"),("unit:88:2:0","unit:88:2, 0"),
                ("unit:88:2:0:via:1:0","unit:88:2,0:via:1,0")})
            {
                seen.Clear();
                var a=Show(v,"battle:99:"+test.Item1,Read);var request=seen.Single();
                seen.Clear();var b=Show(v,"battle:99:"+test.Item2,Read);
                Assert(a.Succeeded==b.Succeeded && TacticalRules.Same(request,seen.Single()) &&
                    a.Feedback==b.Feedback && b.AuditedActions.Count==0,"Changed coordinates, viewer, operation or result.");
            }
            foreach (var suffix in new[]{"attacks:3,0","attacks:2,0:0","attacks:2,","attacks:2,0,1",
                "unit:88:2,0:via:1,","unit:88:2,0:via:1:0","unit:88:2,0:via:3,0","unit:88:2,0:via:1,0:extra",
                "unit:88:2,+0","unit:88:2,1.0","unit:88:2,2147483648","unit:88:approaches","unit:8,8:targets"})
                Assert(!Show(v,"battle:99:"+suffix,_=>throw new Exception("Malformed or hidden cell queried.")).Succeeded,
                    "Unexpected cell "+suffix);
            v.Military.ActiveBattles.Single().ViewerTurn.VisibleArenaTiles.Remove(2);
            Assert(!Show(v,"battle:99:attacks:2,0",_=>throw new Exception("Lost contact.")).Succeeded,
                "Fogged opponent accepted.");
        });
        Run("Approach menu uses observed map edges and only exact, visible origins",()=>
        {
            var v=TacticalView();
            var b=v.Military.ActiveBattles.Single();
            var target=v.Map.ExploredHexTiles[2];
            target.Neighbors.Add(new(){TileIndex=1,Column=1,Row=0});
            target.Neighbors.Add(new(){TileIndex=3,Column=3,Row=0});
            target.Neighbors.Add(new(){TileIndex=0,Column=0,Row=0});
            v.Map.ExploredHexTiles[1].Neighbors.Add(new(){TileIndex=2,Column=2,Row=0});
            int calls=0;
            var selector="battle:99:unit:88:2:0:approaches";
            BattleCellResult Reply(BattleCellRequest q)
            {
                Assert(q.PenultimateTileIndex==1 && q.Viewer==v.Meta.EmpireIndex && q.Unit==88 &&
                    q.GameId==v.Meta.GameId && q.To==2,"Inferred missing edge or checked the wrong seat.");
                calls++;
                return new(){Succeeded=true,Selection=q,SandboxFrame=334,Action=TacticalRules.MoveAttack,
                    PenultimateTileIndex=1,Path=new(){0,1,2}};
            }
            var choice=Show(v,selector,Reply);
            Assert(calls==1 && choice.Succeeded && choice.Feedback.Contains("penultimateTileIndex=1") &&
                !choice.Feedback.Contains("(3,0)") && choice.AuditedActions.Count==0,choice.Feedback);
            var pair=Show(v,"battle:99:unit:88:2,0:approaches",Reply);
            Assert(pair.Succeeded && calls==2 && pair.Feedback==choice.Feedback,"Map pair changed approaches.");
            choice=Show(v,selector,q=>{var r=Reply(q);r.Path=new(){0,2};return r;});
            Assert(!choice.Succeeded && !choice.Feedback.Contains("penultimateTileIndex="),"Changed route accepted.");
            choice=Show(v,selector,q=>{var r=Reply(q);r.Selection.Viewer=2;return r;});
            Assert(!choice.Succeeded && !choice.Feedback.Contains("penultimateTileIndex="),"Another seat accepted.");
            b.ViewerTurn.VisibleArenaTiles.Remove(1);
            choice=Show(v,selector,q=>throw new Exception("Hidden cell queried."));
            Assert(choice.Succeeded && choice.Feedback.Contains("No other visible neighbour"),choice.Feedback);
            b.ViewerTurn.VisibleArenaTiles.Remove(2);
            Assert(!Show(v,selector,q=>throw new Exception("Hostile contact searched in fog.")).Succeeded,
                "Lost contact treated as an empty approach menu.");
        });

        Run("A player-selected visible approach binds inspection, command and actual path", () =>
        {
            var v = TacticalView();
            var b = v.Military.ActiveBattles.Single();
            var request = TacticalRules.Select(v, 99, 88, 2, "inspect", 0, 1);
            Assert(request?.PenultimateTileIndex == 1 && TacticalRules.Select(v, 99, 88, 2, "inspect", 0, 3) == null,
                "An approach crossed a fogged edge.");
            BattleCellResult Result(BattleCellRequest q) => new()
            {
                Selection = q, Action = TacticalRules.MoveAttack, PenultimateTileIndex = 1,
                Path = new() { 0, 1, 2 }, Succeeded = true, SandboxFrame = 333
            };
            var via = Show(v, "battle:99:unit:88:2:0:via:1:0", Result);
            Assert(via.Succeeded && via.Feedback.Contains("penultimateTileIndex=1") && via.AuditedActions.Count == 0,
                "Explicit read-only approach unavailable.");
            foreach (string invalid in new[] { "3:0", "-1:0", "1.0:0", "1:0:extra", "2:0", "0:0" })
                Assert(!Show(v, "battle:99:unit:88:2:0:via:" + invalid, _ => throw new Exception("Invalid path dispatched.")).Succeeded,
                    "Malformed or fogged approach accepted.");
            var args = new Dictionary<string, string> { ["battleId"]="99", ["battleUnitId"]="88",
                ["action"]="move_attack", ["x"]="2", ["y"]="0", ["penultimateTileIndex"]="1" };
            GameActionCommandDto? Command() => SimulationOrderToolHandler.TranslateToBridgeCommand("t","battle_command",args,v).Cmd;
            var order = Command();
            Assert(order != null && TacticalRules.Same(request,TacticalRules.Resolve(v,order.Parameters)),
                "A selected approach was lost in translation.");
            var r = Result(request!);
            Assert(TacticalRules.SafeAnswer(v,request!,r), "Matching attack path rejected.");
            r.Path = new() { 0, 2 };
            Assert(!TacticalRules.SafeAnswer(v,request!,r), "An alternate route silently replaced the player's approach.");
            r.Path = new() { 0, 1, 2 };
            r.PenultimateTileIndex = null;
            Assert(!TacticalRules.SafeAnswer(v,request!,r), "Engine did not honor a forced approach.");
            args["action"] = "attack_unit";
            Assert(Command() == null, "Direct attack consumed a movement-only argument.");
            args["action"] = "move_attack";
            args["penultimateTileIndex"] = "3";
            Assert(Command() == null, "Unseen approach accepted.");
            b.ViewerTurn.VisibleArenaTiles.Remove(1);
            Assert(TacticalRules.Resolve(v,order!.Parameters) == null, "A stale route survived losing visibility.");
        });

        Run("The receipt for a forced approach cannot be established by attack exhaustion alone", () =>
        {
            foreach (bool district in new[] { false, true })
            {
                EmpireCompleteHumanView Sample(float hp)
                {
                    var v = TacticalView();
                    var b = v.Military.ActiveBattles.Single();
                    if (!district)
                    {
                        b.Report.Units[1].HealthRatio=hp;
                        return v;
                    }
                    b.Report.Units[0].ViewerTurn.IsBreachUnit = true;
                    b.Report.Units.RemoveAll(u => u.EmpireIndex != 1);
                    b.BattleUnits.RemoveAll(u => u.EmpireIndex != 1);
                    var h = v.Map.ExploredHexTiles[2];
                    h.DistrictName = "wall";
                    h.TerritoryIndex = 10;
                    v.Map.ExploredTerritories.Add(new() { TerritoryIndex = 10, OwnerEmpireIndex = 2 });
                    b.ViewerTurn.VisibleFortifications.Add(new() { TileIndex = 2, EmpireIndex = 2, HealthRatio = hp });
                    return v;
                }
                var before = Sample(1);
                var after = Sample(.5f);
                after.Meta.SandboxFrame++;
                var action = district ? TacticalRules.MoveBreach : TacticalRules.MoveAttack;
                var q = TacticalRules.Select(before, 99, 88, 2, action, 0, 1);
                Assert(q != null, "Expected a visible attack target.");
                var cmd = new GameActionCommandDto { ActionType = "battle_tactical", Parameters = TacticalRules.Bind(q!, action) };
                var ticket = new GameActionResultDto { Succeeded = true, OrderType = "OrderBattleMoveAndAttack", OrderResponse = "Valid" };
                var actor = after.Military.ActiveBattles.Single().Report.Units[0];
                actor.CanAttack = false;
                bool Applied() => SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,before,after).Outcome ==
                    OrderOutcomeKind.Applied;
                actor.Column = actor.TileIndex = 2;
                Assert(!Applied(), "Arriving at a different position claimed the selected approach.");
                actor.Column = actor.TileIndex = 1;
                Assert(Applied(), "Matching player position and action receipt not recognized.");
                ticket.ActionId="different request";
                Assert(!Applied(),"Another command's ticket was reused.");
                ticket.ActionId=cmd.ActionId;
                if (!district)
                {
                    var target=after.Military.ActiveBattles.Single().Report.Units[1];
                    target.DefinitionName="another contact";
                    Assert(!Applied(),"A different target was credited to the same attack.");
                    target.DefinitionName="target";
                }
                ticket.OrderType = "OrderBattleAttack";
                Assert(!Applied(), "A direct attack ticket confirmed a movement.");
                ticket.OrderType = "OrderBattleMoveAndAttack";
                after.Map.ExploredHexTiles[1].VisibilityState = "ExploredFogged";
                Assert(!Applied(), "Losing sight still confirmed the selected approach.");
            }
        });

        Run("Visible opposing reinforcements require a verified battle side, not a leader ID", () =>
        {
            var v=TacticalView();
            var b=v.Military.ActiveBattles.Single();
            b.ViewerTurn.OwnContenderVerified=true;
            b.ViewerTurn.OwnGroupRole="Attacker";
            v.Meta.KnownFameStandings.Add(new(){EmpireIndex=3});
            var contact=b.Report.Units[1];
            contact.EmpireIndex=b.BattleUnits[1].EmpireIndex=3;
            BattleCellRequest? Attack()=>TacticalRules.Select(v,99,88,2,TacticalRules.Attack);
            Assert(Attack()==null,"An unidentified party was assumed hostile.");
            contact.VisibleGroupRole="Attacker";
            Assert(Attack()==null,"A friendly reinforcement became a target.");
            contact.VisibleGroupRole="Defender";
            var q=Attack();
            Assert(q!=null && q.Target=="visible:3:target" && TacticalRules.VisibleAttackTarget(v,q),
                "A verified opposing reinforcement disappeared behind the leader ID.");
            b.ViewerTurn.OwnContenderVerified=null;
            Assert(Attack()==null,"A lost side verification left a target available.");
            b.ViewerTurn.OwnContenderVerified=true;
            contact.IsVisibleToViewer=false;
            Assert(Attack()==null,"A hidden contact became attackable.");
            b.Report.Units.Remove(contact);
            b.BattleUnits.RemoveAll(u=>u.EmpireIndex==3);
            Assert(TacticalRules.Select(v,99,88,2,TacticalRules.Move)?.Target=="open",
                "An unoccupied visible tile was lost.");
        });

        Run("Tracking and disruption remain bound to one visible army and cannot probe a district", () =>
        {
            foreach (string op in new[]{"track_army","disorganize_army"})
            {
                var v=FieldView();
                var args=new Dictionary<string,string> { ["op"]=op, ["armyId"]="33", ["x"]="2", ["y"]="0",
                    ["unitId"]="31", ["targetArmyId"]="500" };
                GameActionCommandDto? Issue()=>SimulationOrderToolHandler.TranslateToBridgeCommand("agent","agent_action",args,v).Cmd;
                var cmd=Issue()!;
                Assert(cmd.Parameters["targetGuid"]=="500" && FieldOperationRules.Check(v,op,cmd.Parameters)==null,
                    "An observed army was unavailable.");
                args["targetArmyId"]="501";
                Assert(Issue()==null,"Different named target silently replaced.");
                args.Remove("targetArmyId");
                Assert(Issue()==null,"Target identity was selected by tile alone.");
                args["targetArmyId"]="500";
                var after=FieldView();
                after.Meta.SandboxFrame++;
                after.Military.ActiveInfiltrations.Add(new(){ ArmyGuid=33, ArmyEmpireIndex=1, TileIndex=2,
                    InfiltrationType=FieldOperationRules.Tag(op) });
                after.Military.VisibleForeignArmies[0].ArmyGuid=after.Map.ExploredHexTiles[2].VisibleArmyGuid=999;
                var receipt=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,
                    new(){Succeeded=true,OrderType=op=="track_army"?"OrderTrackArmy":"OrderDisorganizeArmy"},v,after);
                Assert(FieldOperationRules.Check(after,op,cmd.Parameters)!=null && receipt.Outcome!=OrderOutcomeKind.Applied,
                    "Another army at the same tile produced a positive receipt.");
                v.Military.VisibleForeignArmies.Clear();
                var h=v.Map.ExploredHexTiles[2];
                h.VisibleArmyGuid=0;
                h.DistrictName="Extension";
                h.TerritoryIndex=4;
                v.Map.ExploredTerritories.Add(new(){TerritoryIndex=4,OwnerEmpireIndex=2});
                Assert(FieldOperationRules.VisibleForeignEntity(v,2) && Issue()==null &&
                    FieldOperationRules.Check(v,op,cmd.Parameters)!=null,"A district was substituted for a visible field army.");
            }
        });

        Run("A mobile player tool advertises an own selection, never a movement guarantee", () =>
        {
            var v=FieldView();
            v.Military.OwnArmies.Clear();
            v.Military.OwnArmies.Add(new(){ OwnerEmpireIndex=1,ArmyGuid=211,IsLocked=null,
                Units={new(){UnitGuid=231,MovementRatio=0}} });
            foreach (var action in new[] {"move_army","army_transfer","attack","auto_explore"})
            {
                Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability(action,v).IsAvailable,
                    "A local mobility heuristic hid the selected seat's command.");
                v.Military.OwnArmies[0].OwnerEmpireIndex=2;
                Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability(action,v).IsAvailable,
                    "A foreign actor unlocked an own command.");
                v.Military.OwnArmies[0].OwnerEmpireIndex=1;
            }
        });

        Run("Sortie contacts use reported battle groups independently from current attack roles", () =>
        {
            var v=TacticalView();
            var b=v.Military.ActiveBattles.Single();
            var t=b.ViewerTurn;
            var row=b.Report.Units[1];
            t.OwnGroupRole="Defender";
            t.OwnContenderVerified=true;
            row.VisibleGroupRole="Attacker";
            b.Report.Attacker=new(){Role="Attacker",LeaderEmpireIndex=2};
            b.Report.Defender=new(){Role="Defender",LeaderEmpireIndex=1};
            BattleCellRequest? Attack()=>TacticalRules.Select(v,99,88,2,TacticalRules.Attack);
            Assert(Attack()?.Target=="visible:2:target","A city sortie lost the opposing siege group.");
            row.VisibleGroupRole="Defender";
            Assert(Attack()==null,"A member of the own group became a target during a sortie.");
            row.VisibleGroupRole="Attacker";
            t.OwnGroupRole="Attacker";
            Assert(Attack()==null,"The group assignment contradicts the verified leader.");
            t.OwnGroupRole="Defender";
            b.Report.Defender.LeaderEmpireIndex=3;
            Assert(Attack()==null,"Another battle's group assignment was accepted.");
            b.Report.Defender.LeaderEmpireIndex=1;
            b.AttackerEmpireIndex=b.Report.AttackerEmpireIndex=3;
            t.ViewerRole="Reinforcement";
            b.Report.Defender.LeaderEmpireIndex=3;
            Assert(Attack()?.Target=="visible:2:target","Reinforcing a city during its sortie broke target selection.");
            t.OwnContenderVerified=false;
            Assert(Attack()==null,"Unverified reinforcement gained input in a sortie.");
        });

        Run("A reinforcing seat may inspect only its confirmed side and phase", () =>
        {
            var v = TacticalView();
            var b = v.Military.ActiveBattles.Single();
            b.AttackerEmpireIndex = b.Report.AttackerEmpireIndex = 0;
            b.ViewerTurn.ViewerRole = "Reinforcement";
            b.ViewerTurn.OwnGroupRole = "Attacker";
            Assert(TacticalRules.Select(v, 99, 88, 2, TacticalRules.Attack) == null,
                "An unverified reinforcement gained input.");
            b.ViewerTurn.OwnContenderVerified = true;
            Assert(TacticalRules.Select(v, 99, 88, 2, TacticalRules.Attack) != null, "A current reinforcing actor lost sight.");
            b.ViewerTurn.OwnGroupRole = "Defender";
            Assert(TacticalRules.Select(v, 99, 88, 2, TacticalRules.Attack) == null, "An ally was marked as a target.");
            b.EmpirePlayingIndex = 2;
            Assert(TacticalRules.Select(v, 99, 88, 0, "inspect") == null, "An opponent's phase enabled input.");
        });

        Run("Combined tactical restrictions retain actor reasons without disclosing private blockers",()=>
        {
            var v=TacticalView();
            v.Military.ActiveBattles[0].Report.Units[0].IsRangedUnit=true;
            var q=TacticalRules.Select(v,99,88,2,"inspect");
            string reasons=TacticalRules.ActorFlags("OutOfSight, BlockedByNeighbour, TooFar",true);
            Assert(reasons=="OutOfSight, TooFar" && TacticalRules.ActorFlags("BlockedByNeighbour",false)==null &&
                TacticalRules.ActorFlags("OutOfSight, TooFar",false)=="TooFar","Reason filtering lost a safe bit or showed a private bit.");
            var e=new BattleCellResult{Selection=q,SandboxFrame=333,OutOfSight=true,ActorRestriction=reasons};
            string Hint()=>TacticalRules.ExplainRestriction(v,q,e);
            Assert(Hint().Contains("TooFar") && Hint().Contains("OutOfSight"),"A combined reason erased a visible failure.");
            e.ActorRestriction="OutOfSight, BlockedByNeighbour";
            Assert(Hint()=="","Receipt accepted an unrecognized reason.");
            e.ActorRestriction=reasons;
            e.LineOfSightObstructionTileIndex=3;
            Assert(Hint()=="","A multi-bit reply exposed a hidden tile.");
        });
        Run("A positive pre-confirmation withdrawal reading cannot be reused during deployment",()=>
        {
            var b=TacticalView().Military.ActiveBattles.Single();
            b.BattleState=b.ViewerTurn.BattleState="Deployment";
            bool Allows()=>BattleActionPolicy.Evaluate(b,1,false).AllowedBattleCommands.Contains("retreat");
            Assert(!Allows(),"No native reading allowed withdrawal.");
            b.ViewerTurn.CanRetreatNow=true;
            Assert(!Allows(),"A stale positive confirmation reading authorised retreat in deployment.");
            b.BattleState=b.ViewerTurn.BattleState="Confirmation";
            b.ViewerTurn.OwnContenderVerified=true;b.ViewerTurn.OwnConfirmationReady=false;
            Assert(Allows(),"A positive pre-confirmation withdrawal reading was overwritten.");
            b.ViewerTurn.CanRetreatNow=false;
            Assert(!Allows(),"Native refusal ignored.");
        });

        Run("OutOfSight can locate an already observed blocker but cannot identify new units", () =>
        {
            var v = TacticalView();
            var b = v.Military.ActiveBattles.Single();
            b.Report.Units[0].IsRangedUnit = true;
            var q = TacticalRules.Select(v,99,88,2,"inspect");
            var denied = new BattleCellResult { Selection=q, SandboxFrame=333, ActorRestriction="OutOfSight", OutOfSight=true };
            string Text() => TacticalRules.ExplainRestriction(v,q,denied);
            Assert(Text().Contains("OutOfSight") && !Text().Contains("(1,0)"), "Unlocated obstruction was lost.");
            denied.LineOfSightObstructionTileIndex = 3;
            Assert(Text() == "", "A hidden obstruction was disclosed.");
            denied.LineOfSightObstructionTileIndex = 1;
            Assert(Text() == "", "A terrain tile exposed an unknown blocker.");
            b.Report.Units.Add(new() { EmpireIndex=1, TileIndex=1, Column=1, Row=0, IsVisibleToViewer=true,
                BattleUnitGuid=89, BattleUnitState="Deployed" });
            Assert(Text().Contains("(1,0)"), "Visible known blocker missing.");
            denied.ActorRestriction = "TooFar";
            Assert(Text() == "", "A different failure carried obstruction coordinates.");
            denied.ActorRestriction = "OutOfSight";
            b.Report.Units[1].IsVisibleToViewer = false;
            Assert(Text() == "", "A withdrawn contact was still usable.");
        });

        Run("Fortification forecasts bind an intact visible wall without a secondary entity handle", () =>
        {
            var v = TacticalView();
            var b = v.Military.ActiveBattles.Single();
            b.Report.Units[0].ViewerTurn.IsBreachUnit = true;
            var h = v.Map.ExploredHexTiles[1];
            h.DistrictName = "Visible wall";
            h.TerritoryIndex = 12;
            v.Map.ExploredTerritories.Add(new() { TerritoryIndex=12, OwnerEmpireIndex=2 });
            var wall = new VisibleFortification { EmpireIndex=2, TileIndex=1, HealthRatio=.5f };
            b.ViewerTurn.VisibleFortifications.Add(wall);
            var forecast = new BattleExchangeForecast { OwnBattleUnit=88, ContactTile=1, TargetIsFortification=true,
                AttackerTileIndex=0, OwnStrength=19, ContactStrength=22, DamageMin=0, DamageMax=4,
                OwnCombatStrengthBreakdown = new() { new() { BaseValue="Deficit", Gain=-1.125m, OwnLabel="Own modifier" } },
                ContactCombatStrengthBreakdown = new() { new() { BaseValue="Standard", Gain=0 } } };
            BattleCellResult Result(BattleCellRequest q) => new() { Selection=q, SandboxFrame=333, Succeeded=true,
                Action=TacticalRules.Breach, Forecast=forecast };
            var report = Show(v,"battle:99:unit:88:1:0",Result);
            Assert(report.Succeeded && report.Feedback.Contains("Damage to fortification 0") &&
                report.Feedback.Contains("-1.125") && report.Feedback.Contains("Standard 0") && report.AuditedActions.Count == 0,
                "The pair-specific wall preview lost a zero value or signed breakdown.");
            var q = TacticalRules.Select(v,99,88,1,"inspect");
            bool Safe() => TacticalRules.SafeAnswer(v,q,Result(q));
            forecast.ContactCombatStrengthBreakdown[0].OwnLabel = "private";
            Assert(!Safe(), "Enemy source labels crossed the player boundary.");
            forecast.ContactCombatStrengthBreakdown[0].OwnLabel = null;
            forecast.ContactCombatStrengthBreakdown[0].BaseValue = "PrivateUnitName";
            Assert(!Safe(), "An unrecognized base kind smuggled a private label.");
            forecast.ContactCombatStrengthBreakdown[0].BaseValue = "Standard";
            forecast.TargetIsFortification = false;
            Assert(!Safe(), "A unit forecast replaced a wall forecast.");
            forecast.TargetIsFortification = true;
            forecast.AttackerTileIndex = 2;
            Assert(!Safe(), "An unrelated attack origin was accepted.");
            forecast.AttackerTileIndex = 0;
            wall.HealthRatio = 0;
            Assert(!Safe(), "Destroyed wall still authorized a forecast.");
        });
    }
}
