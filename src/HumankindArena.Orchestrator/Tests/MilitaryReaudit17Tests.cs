using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMilitaryReaudit17Tests(Action<string,Action> Run)
    {
        RunHeldFieldStarts(Run);
        RunForestTileTests(Run);
        RunMilitaryReads19Tests(Run);
        RunBattleResultHistoryTests(Run);
        Run("A breach unit can select an occupied visible wall without a unit-attack permission",()=>
        {
            var v=TacticalView();
            var b=v.Military.ActiveBattles.Single();
            var actor=b.Report.Units.First();
            var h=v.Map.ExploredHexTiles[2];
            h.TerritoryIndex=7;
            h.DistrictName="Observed city";
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=7,OwnerEmpireIndex=2});
            b.ViewerTurn.VisibleFortifications.Add(new(){TileIndex=2,EmpireIndex=2,HealthRatio=.7f});
            actor.CanAttack=false;
            actor.ViewerTurn.IsBreachUnit=true;
            BattleCellRequest? Select(string op)=>TacticalRules.Select(v,99,88,2,op);
            Assert(Select(TacticalRules.Breach)==null,"The occupied wall displaced the normal unit target.");
            actor.ViewerTurn.CannotAttackUnits=true;
            var q=Select("inspect");
            Assert(q?.Target=="fort:2" && Select(TacticalRules.Attack)==null,"CannotAttack targeted a garrison.");
            foreach (string op in new[]{ TacticalRules.Breach,TacticalRules.MoveBreach })
            {
                var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("id","battle_command",
                    new() {["battleId"]="99",["action"]=op,["battleUnitId"]="88",["x"]="2",["y"]="0"},v).Cmd;
                Assert(cmd!=null && TacticalGuard.Same(q,TacticalGuard.Resolve(v,cmd.Parameters)),"The native wall binding was lost.");
                var answer=new BattleCellResult {Selection=q,Action=op,Succeeded=true,SandboxFrame=333,
                    Path=op==TacticalRules.Breach ? new() : new(){0,1}};
                Assert(TacticalRules.SafeAnswer(v,q!,answer),"Missing valid move-to-wall or wall cursor.");
            }
            actor.ViewerTurn.CannotAttackUnits=null;
            Assert(Select(TacticalRules.Breach)==null,"A nullable tag read granted mixed-target selection.");
            actor.ViewerTurn.CannotAttackUnits=true;
            h.VisibilityState="ExploredFogged";
            Assert(Select(TacticalRules.Breach)==null,"A wall survived fog.");
        });

        Run("A breach receipt requires this unit's new action and a visible loss on the selected wall",()=>
        {
            static EngineFlags Actions(string bits,params string[] names)=>new(){EnumType="BattleUnitAction",MaskHex=bits,Names=names};
            static EmpireCompleteHumanView View(float hp)
            {
                var v=TacticalView();var b=v.Military.ActiveBattles.Single();var actor=b.Report.Units[0];
                actor.CanAttack=false;actor.ViewerTurn.CannotAttackUnits=true;actor.ViewerTurn.IsBreachUnit=true;
                actor.ViewerTurn.OwnRoundActions=Actions("0x0");
                var h=v.Map.ExploredHexTiles[2];h.TerritoryIndex=1;h.DistrictName="Station";
                v.Map.ExploredTerritories.Add(new(){TerritoryIndex=1,OwnerEmpireIndex=2});
                b.ViewerTurn.VisibleFortifications.Add(new(){TileIndex=2,EmpireIndex=2,HealthRatio=hp});
                return v;
            }
            var before=View(.8f);var after=View(.5f);after.Meta.SandboxFrame++;
            var q=TacticalRules.Select(before,99,88,2,TacticalRules.Breach);
            Assert(q!=null,"Occupied wall unavailable.");
            var cmd=new GameActionCommandDto{ActionType="battle_tactical",Parameters=TacticalRules.Bind(q!,TacticalRules.Breach)};
            var ticket=new GameActionResultDto{Succeeded=true,OrderType="OrderBattleAttack",OrderResponse="Valid",PostOrderResponse="Valid"};
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,before,after).Outcome==OrderOutcomeKind.Applied;
            var a=before.Military.ActiveBattles.Single().Report.Units[0].ViewerTurn;
            var z=after.Military.ActiveBattles.Single().Report.Units[0].ViewerTurn;
            Assert(!Applied(),"An unrelated attack against the same wall confirmed a breach.");
            z.OwnRoundActions=Actions("0x3","HasMoved","HasAttacked");
            Assert(Applied(),"The registered first breach did not confirm.");
            a.OwnRoundActions=z.OwnRoundActions;
            Assert(!Applied(),"The same attack was counted twice.");
            z.OwnRoundActions=Actions("0xF","HasMoved","HasAttacked","HasMovedTwice","HasAttackedTwice");
            Assert(Applied(),"The registered second breach did not confirm.");
            after.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
            Assert(!Applied(),"A hidden wall was used as evidence.");
        });

        Run("The native battle cursor owns playability, with visible masks, terrain, and typed future base values",()=>
        {
            var v=TacticalView();
            var actor=v.Military.ActiveBattles.Single().Report.Units.First();
            actor.ViewerTurn.IsDeployedAndIdle=null;
            actor.CanAttack=false;
            actor.CanMove=false;
            var q=TacticalGuard.Select(v,99,88,2,"inspect");
            Assert(q!=null && TacticalGuard.Select(v,99,88,2,TacticalGuard.Attack)!=null,
                "A stale playability field intercepted the cursor.");
            var r=new BattleCellResult{Selection=q,SandboxFrame=333,ActorRestriction="OutOfSight, OutOfRoundMovement",
                OutOfSight=true,LineOfSightObstructionTileIndex=1,ActionFailureMask=new(){EnumType="BattleAttackFailureFlags",
                    MaskHex="0x100004",Names=["OutOfSight","OutOfRoundMovement"]}};
            Assert(TacticalRules.ExplainRestriction(v,q!,r).Contains("(1,0)"),"Lost terrain obstruction.");
            r.LineOfSightObstructionTileIndex=3;
            Assert(!TacticalGuard.SafeFailure(v,q!,r),"Hidden obstruction exposed.");
            r.LineOfSightObstructionTileIndex=null;r.OutOfSight=null;
            r.ActionFailureMask.Names=[r.ActorRestriction="BlockedByNeighbour"];
            r.ActionFailureMask.MaskHex="0x20000000";
            Assert(!TacticalGuard.SafeFailure(v,q!,r),"Unknown neighbour disclosed.");
            v.Map.ExploredHexTiles[0].Neighbors.Add(new(){TileIndex=2});
            Assert(TacticalGuard.SafeFailure(v,q!,r),"Confirmed visible neighbour dropped.");
            var answer=new BattleCellResult{Selection=q,Action="attack_unit",Succeeded=true,SandboxFrame=334,
                Forecast=new(){AttackerTileIndex=0,OwnBattleUnit=88,ContactTile=2,ContactStrength=4,DamageMin=1,DamageMax=2,
                    ContactCombatStrengthBreakdown=new(){new(){BaseValue="FutureKind",BaseValueCode=92,Gain=0}}}};
            Assert(TacticalRules.SafeAnswer(v,q!,answer),"Native base values were limited to four names.");
            answer.Forecast.ContactCombatStrengthBreakdown[0].OwnLabel="private";
            Assert(!TacticalRules.SafeAnswer(v,q!,answer),"A private contact label was exported.");
        });

        Run("District militia and confirmed visible allied units retain strength without leaking allied identities",()=>
        {
            var v=FieldView();
            var req=new BattlePreviewRequestDto{ArmyGuid=33,TargetDistrictGuid=706,ExpectedGameId=v.Meta.GameId,
                ExpectedLoadId=v.Meta.LoadId,ExpectedTurn=v.Meta.Turn};
            var h=v.Map.ExploredHexTiles[2];h.TerritoryIndex=77;h.DistrictName="Borough";
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=77,OwnerEmpireIndex=2,SettlementGuid=706,SettlementCenterTileIndex=2});
            var p=new BattlePreviewDto{ ViewerEmpireIndex=1,AttackerEmpireIndex=1,AttackerArmyGuid=33,AttackerTileIndex=0,
                AttackerPositionTileIndex=0,Turn=v.Meta.Turn,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,
                DefenderGuid=706,DefenderEmpireIndex=2,DefenderKind="MainBorough",BattleTileIndex=2,BattleColumn=2,BattleRow=0,
                EngineValid=true,IsValid=true,IsFinished=false,Succeeded=true,ResultFrame=v.Meta.SandboxFrame,
                RequestStatus="Completed",Attacker=new(){EmpireIndex=1},Defender=new(){EmpireIndex=2}};
            var g=p.Defender;
            var militia=new BattlePreviewUnitDto {EmpireIndex=2,UnitDefinitionName="Militia",GroupRole="Defender",
                IsSettlementMilitia=true,IsVisibleToViewer=true,TileIndex=-1,Column=-1,Row=-1};
            g.Units.Add(militia);
            bool Safe()=>PlayerViewBoundary.VisibleBattlePreview(v,req,p);
            PreviewVisibility.FinishGroup(g,1,1,7,7m);
            Assert(Safe() && g.MainCombatStrength==7,"A city guard without an army lost its native strength.");
            militia.UnitGuid=9;Assert(!Safe(),"A militia row carried a unit handle.");militia.UnitGuid=null;
            h.VisibilityState="ExploredFogged";Assert(!Safe(),"Hidden city guard became known.");h.VisibilityState="LiveVisible";
            v.Military.VisibleForeignArmies.Add(new(){ArmyGuid=601,TileIndex=1,Column=1,OwnerEmpireIndex=3});
            var ally=new BattlePreviewArmyRefDto{ArmyGuid=601,EmpireIndex=3,TileIndex=1,Column=1,Row=0,IsVisibleToViewer=true};
            g.Units.Add(new(){EmpireIndex=3,ArmyGuid=601,UnitDefinitionName="Ally",IsVisibleToViewer=true,
                GroupRole="Defender",TileIndex=1,Column=1,Row=0});
            g.PotentialThirdPartyArmies.Add(ally);
            PreviewVisibility.FinishGroup(g,2,2,10,10m);
            Assert(!Safe(),"A potential ally was treated as confirmed.");
            g.PotentialThirdPartyArmies.Clear();g.ReinforcementArmies.Add(ally);
            Assert(Safe(),"A visible confirmed third-party ally was dropped.");
            v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            Assert(!Safe(),"Lost contact yielded a projected reinforcement.");
        });

        Run("Reinforcement lifecycle follows the contender, never the opposite leader or spectator",()=>
        {
            var v=TacticalView();var b=v.Military.ActiveBattles.Single();var t=b.ViewerTurn;
            b.AttackerEmpireIndex=b.Report.AttackerEmpireIndex=0;
            t.ViewerRole="Reinforcement";t.OwnGroupRole="Defender";
            t.OwnContenderVerified=true;t.CanConfirmNow=true;t.OwnConfirmationReady=false;
            t.CanSetAutoDeployNow=true;t.CanSetAiControlNow=true;t.RequireManualBattles=true;
            b.DefenderConfirmationReady=true;
            b.BattleState=t.BattleState="Confirmation";
            bool Allows(string key)=>BattleActionPolicy.Evaluate(b,1,false).AllowedBattleCommands.Contains(key);
            bool Lock()=>MandatoryDecisionService.BattleRequiresViewerCommandNow(v,b);
            Assert(Lock() && Allows("confirm") && !Allows("instant") && !Allows("retreat") && !Allows("surrender"),
                "Confirmation picked the defender or granted leader actions.");
            t.OwnConfirmationReady=true;
            Assert(!Lock() && !Allows("confirm") && MandatoryDecisionService.IsViewerWaitingForOpponentConfirmation(b,1),
                "Own confirmation was ignored.");
            b.BattleState=t.BattleState="Deployment";t.DeploymentReady=false;
            Assert(Allows("end_deployment") && Lock(),"A verified contender could not finish deployment.");
            b.BattleState=t.BattleState="ContenderRound";
            Assert(Allows("end_round") && Lock(),"The reinforcing seat could not end its own round.");
            b.BattleState=t.BattleState="ResultAcknowledge";b.IsFinished=true;
            t.CanAcknowledgeResultNow=true;t.HasAcknowledgedPhase=false;
            Assert(Allows("ack") && Lock(),"A participant could not acknowledge the result.");
            t.OwnContenderVerified=null;
            Assert(!Allows("ack") && !Lock(),"An observer received a command.");
            t.OwnContenderVerified=true;t.OwnGroupRole=null;
            Assert(!Allows("ack") && !Lock(),"An unverified group granted a command.");
        });

        Run("Verified reserve queues and occupied district facts survive a non-input phase",()=>
        {
            var v=TacticalView();var b=v.Military.ActiveBattles.Single();var t=b.ViewerTurn;
            t.OwnContenderVerified=true;t.OwnGroupRole="Attacker";
            t.BattleState=b.BattleState="ContenderRoundAcknowledge";
            t.OwnReserves.Add(new(){Units={77}});
            b.Report.Units.Add(new(){EmpireIndex=1,BattleUnitGuid=77,IsVisibleToViewer=true,BattleUnitState="Reserve",ViewerTurn=new()});
            var h=v.Map.ExploredHexTiles[1];h.TerritoryIndex=3;h.DistrictName="Occupied";
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=3,OwnerEmpireIndex=1});
            v.Meta.KnownFameStandings.Add(new(){EmpireIndex=3});
            var wall=new VisibleFortification{EmpireIndex=3,TileIndex=1,HealthRatio=.35f,VisibleGroupRole="Defender"};
            t.VisibleFortifications.Add(wall);
            Assert(wall.Visible(v,b) && ReserveQueueChecks.Valid(b,1) && !TacticalRules.IsOurPhase(b,1),
                "Reading a non-action phase lost an observed formation or granted input.");
            b.BattleState=t.BattleState="ContenderRound";
            b.Report.Units[0].ViewerTurn.IsBreachUnit=true;
            Assert(TacticalRules.Select(v,99,88,1,TacticalRules.Breach)?.Target=="fort:3","An observed third-party wall was dropped.");
            wall.VisibleGroupRole="Attacker";
            Assert(TacticalRules.Select(v,99,88,1,TacticalRules.Breach)==null,"A friendly wall was offered as hostile.");
            b.Report.Units.Last().EmpireIndex=2;
            Assert(!ReserveQueueChecks.Valid(b,1),"An opponent's reserve crossed the boundary.");
        });

        Run("Strike selection preserves a contributing subset and binds each visible site without a target handle",()=>
        {
            var v=FieldView();var m=v.Military;
            m.VisibleForeignArmies.Clear();var h=v.Map.ExploredHexTiles[2];h.VisibleArmyGuid=0;h.TerritoryIndex=8;
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=8,RoundHouseIndex=0,OwnerEmpireIndex=2});
            var site=new VisibleStrikeSite{Kind="Roundhouse",TileIndex=2};
            m.VisibleStrikeSites.Add(site);
            StrikeSelection? Select()=>StrikePreviewRules.Select(v,"air_strike",700,[71,72],2);
            var q=Select();
            Assert(q!=null && StrikePreviewRules.Current(v,q),"Visible station dropped.");
            var effect=new BombardResultDto{TileIndex=2,EmpireIndex=-1,TargetEntityType="Roundhouse",
                HealthDamageMinimum=1,HealthDamageMaximum=2};
            var p=new BombardPreviewDto{Available=true,IsValid=true,CenterTileIndex=2,DamageActionType="AirStrike",
                AttackerEmpireIndex=1,AttackerInvolvedUnitCount=1,Results={effect}};
            var answer=new StrikeAnswer{Selection=q,Preview=p,SandboxFrame=333};
            Assert(StrikePreviewRules.Safe(v,q!,answer),"Legal mixed-squadron preview rejected.");
            p.AttackerInvolvedUnitCount=3;
            Assert(!StrikePreviewRules.Safe(v,q!,answer),"The contributor count exceeded the bound selection.");
            p.AttackerInvolvedUnitCount=1;
            effect.EntityGuid=999;
            Assert(!StrikePreviewRules.Safe(v,q!,answer),"An opaque station identifier escaped.");
            effect.EntityGuid=null;
            site.Kind="MinorSpawnPoint";site.MinorEmpireIndex=6;
            Assert(Select()==null && !StrikePreviewRules.Current(v,q!),"An unknown minor or obsolete station was visible.");
            v.Diplomacy.KnownMinorFactions.Add(new(){MinorEmpireIndex=6});
            var camp=Select();effect.EmpireIndex=6;effect.TargetEntityType="None";answer.Selection=camp;
            Assert(camp!=null && StrikePreviewRules.Safe(v,camp,answer),"A met camp could not carry the native result.");
            h.VisibilityState="ExploredFogged";
            Assert(Select()==null && !StrikePreviewRules.Safe(v,camp!,answer),"Lost sight gave access to a camp.");
        });

        Run("Report acknowledgements list the current recipient keys, never a heading, stale key or a different seat",()=>
        {
            var v=FieldView();
            var rows=v.Military.ReportAcknowledgements;
            PendingReportAck Ack(char c,int i,int turn)=>new(){Viewer=i,Turn=turn,ReportId=new string(c,64),
                Action="ack_bombardment",Phase="ArtilleryStrike",OwnParticipationVerified=true};
            var match=Ack('B',1,v.Meta.Turn);
            var other=Ack('A',1,v.Meta.Turn);
            rows.AddRange([match,other,Ack('C',2,v.Meta.Turn),Ack('D',1,v.Meta.Turn-1)]);
            DynamicToolPaletteSnapshot Choices()
            {
                var result=TurnToolCatalog.EvaluateDynamicPalette(v,new HashSet<string>());
                EmpireTurnToolSession.CurrentReportInput(result,v);
                return result;
            }
            const string name="acknowledge_report";
            string[] Keys(DynamicToolPaletteSnapshot menu)
            {
                int index=menu.ActiveToolNames.IndexOf(name);
                return System.Text.Json.JsonSerializer.SerializeToElement(menu.OpenAiTools[index])
                    .GetProperty("function").GetProperty("parameters").GetProperty("properties")
                    .GetProperty("reportId").GetProperty("enum").EnumerateArray().Select(x=>x.GetString()!).ToArray();
            }
            var original=Choices();
            Assert(Keys(original).SequenceEqual(new[]{other.ReportId,match.ReportId}),"Unauthorised or missing report choice.");
            rows.Remove(other);
            Assert(Keys(Choices()).Single()==match.ReportId && Keys(original).Length==2,"Frame changed previous menu.");
            rows.Add(match);
            Assert(!Choices().ActiveToolNames.Contains(name),"An ambiguous receipt was selectable.");
            rows.Clear();
            Assert(!Choices().ActiveToolNames.Contains(name),"Closed report was offered.");
            var def=System.Text.Json.JsonSerializer.Serialize(TurnToolCatalog.AllSpecs[name].OpenAiDefinition);
            Assert(!def.Contains(match.ReportId),"Report escaped into another seat's tool catalog.");
        });
        Run("Native formation quotes must cover the exact own selection and never replace single-unit evidence",()=>
        {
            ulong[] ids=[7,8];
            Assert(FieldIdentity.SameCareSelection(ids,[8,7]) &&
                !FieldIdentity.SameCareSelection(ids,[7]) && !FieldIdentity.SameCareSelection(ids,[7,8,8]) &&
                !FieldIdentity.SameCareSelection(ids,[7,9]) && !FieldIdentity.SameCareSelection([7,7],[7]) &&
                !FieldIdentity.SameCareSelection([0],[0]) && !FieldIdentity.SameCareSelection([],[]),"Incomplete selection.");
            var v=TacticalView();
            var army=new ArmyCompleteState{OwnerEmpireIndex=1,ArmyGuid=77,HealCostKnown=true,HealCostExact=12.25m,
                HealCost=12.25f,Units={new(){UnitGuid=7,CanHealNow=true,HealthRatio=.4f,HealCostExact=4m},
                    new(){UnitGuid=8,HealthRatio=.6f,HealCostExact=8.25m}}};
            v.Military.OwnArmies.Add(army);
            string Text()=>EnginePanelInspector.FormatArmyHealStatusTag(army,v);
            Assert(Text().Contains("1/1 ready among your checked units only") && Text().Contains("12.25 Money") &&
                Text().Contains("Unknown") && Text().Contains("4 Money"),Text());
            army.HealCostExact=null;
            Assert(!Text().Contains("Game quote"),"A stale single replaced a missing exact formation quote.");
            army.HealCostExact=0;
            Assert(Text().Contains("Game quote for all listed units=0 Money"),"Real zero quote lost.");
            army.OwnerEmpireIndex=2;
            Assert(Text()=="","Another player's prices exported.");
            var src=V065Code("src/HumankindLLMBridge/Extractors/OwnFormationQuote.cs");
            Assert(src.Contains("ComputeHealActionInfos") && src.Contains("ComputeUpgradeActionInfos") &&
                src.Contains("FormationQuoteScope.Bound") && V065Code("src/PlayerScope/BridgeGuard/FormationQuoteScope.cs").Contains("FieldIdentity.SameCareSelection") && !src.Contains("LocalEmpire") && !src.Contains(".Sum("),
                "A fabricated or global quote path was introduced.");
        });

        Run("Published report slots reject stale pool rows, unused capacity and invalid metadata",()=>
        {
            int[] slots={1,4,1,0,5};
            var rows=FieldIdentity.PublishedReportSlots(2,2,8,slots,3,6);
            Assert(rows.SequenceEqual(new[]{1,4}),"Unpublished, repeated or spare slots escaped.");
            Assert(!FieldIdentity.PublishedReportSlots(2,1,8,slots,2,6).Any() &&
                   !FieldIdentity.PublishedReportSlots(2,2,-1,slots,2,6).Any() &&
                   !FieldIdentity.PublishedReportSlots(2,2,8,slots,6,6).Any() &&
                   !FieldIdentity.PublishedReportSlots(2,2,8,slots,1,1).Any(),"Unbound stack or invalid range.");
            var src=V065Code("src/HumankindLLMBridge/Orders/PlayerReportOrders.cs");
            Assert(src.Contains("stack.AftermathAllocationIndexCount") && src.Contains("row.IsEmpireConcerned(seat)") &&
                src.Contains("row.TileIndex!=stack.TileIndex") && src.Contains("lu.EmpireIndex==seat") &&
                src.Contains("b.SimulationEntityGUID!=(ulong)battleId") && !src.Contains("bu.BattleIndex == bi && bu.TileIndex == targetTile"),
                "A foreign contact can prove a player's participation or an unfinalized report is exposed.");
        });

        Run("All five mission acknowledgements bind the correct seat, native order, ticket and disappearing key",()=>
        {
            foreach (var (action,phase,native) in new[]{
                ("ack_bombardment","ArtilleryStrike","OrderAcknowledgeBombardmentAftermath"),
                ("ack_air_strike_start","Start","OrderAirStrikeStartAcknowledge"),
                ("ack_air_strike_result","ResultAcknowledge","OrderAirStrikeResultAcknowledge"),
                ("ack_artillery_strike_start","Start","OrderArtilleryStrikeStartAcknowledge"),
                ("ack_artillery_strike_result","ResultAcknowledge","OrderArtilleryStrikeResultAcknowledge")})
            {
                var before=TacticalView();
                var after=TacticalView();
                after.Meta.SandboxFrame++;
                var receipt=new PendingReportAck{Viewer=1,Turn=before.Meta.Turn,Action=action,Phase=phase,
                    ReportId=new string('A',64),OwnParticipationVerified=true};
                before.Military.ReportAcknowledgements.Add(receipt);
                var args=new Dictionary<string,string>{{"reportId",receipt.ReportId}};
                var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("own-report","acknowledge_report",args,before).Cmd;
                Assert(cmd?.ActionType==action && cmd.Parameters.Count==1 && cmd.Parameters["reportId"]==receipt.ReportId,
                    "Wrong order or report selection.");
                var ticket=new GameActionResultDto{ActionId=cmd!.ActionId,ActionType=action,OrderType=native,
                    Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid"};
                OrderOutcomeKind Result()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,before,after).Outcome;
                Assert(Result()==OrderOutcomeKind.Applied,"Missing acknowledgement receipt for "+action);
                after.Military.ReportAcknowledgements.Add(receipt);
                Assert(Result()==OrderOutcomeKind.PendingOrUnverified,"Still pending.");
                after.Military.ReportAcknowledgements.Clear();
                ticket.ActionId="other";
                Assert(Result()==OrderOutcomeKind.PendingOrUnverified,"Another action's ticket.");
                ticket.ActionId=cmd.ActionId;
                ticket.OrderType="OrderBattleResultAcknowledge";
                Assert(Result()!=OrderOutcomeKind.Applied,"Different native order.");
                ticket.OrderType=native;
                ticket.PostOrderResponse=null;
                Assert(Result()!=OrderOutcomeKind.Applied,"No native receipt.");
                ticket.PostOrderResponse="Valid";
                receipt.TileIndex=1;
                receipt.OwnParticipationVerified=null;
                Assert(Result()!=OrderOutcomeKind.Applied && !PlayerMissionReports.Pending(before).Any(),
                    "A visible tile is not proof of participation.");
                receipt.OwnParticipationVerified=true;
                receipt.Viewer=2;
                Assert(Result()!=OrderOutcomeKind.Applied && !PlayerMissionReports.Pending(before).Any(),"Wrong seat.");
            }
        });

        Run("Only an outstanding participant result can accept a battle acknowledgement and close on a fresh view",()=>
        {
            var before=TacticalView();
            var after=TacticalView();
            after.Meta.SandboxFrame++;
            var old=before.Military.ActiveBattles.Single();
            var next=after.Military.ActiveBattles.Single();
            old.BattleState=old.ViewerTurn.BattleState=next.BattleState=next.ViewerTurn.BattleState="ResultAcknowledge";
            old.ViewerTurn.HasAcknowledgedPhase=false;
            old.ViewerTurn.CanAcknowledgeResultNow=true;
            next.ViewerTurn.HasAcknowledgedPhase=true;
            next.ViewerTurn.CanAcknowledgeResultNow=false;
            var cmd=new GameActionCommandDto{ActionId="my-ack",ActionType="acknowledge_battle_result",
                Parameters=new(){{"battleGuid","99"}}};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderType="OrderBattleResultAcknowledge",
                Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid"};
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,before,after).Outcome==OrderOutcomeKind.Applied;
            Assert(Applied(),"Pending result transition missing.");
            next.BattleState=next.ViewerTurn.BattleState="ContenderRoundAcknowledge";
            Assert(!Applied(),"Automatic animation transition.");
            after.Military.ActiveBattles.Clear();
            Assert(Applied(),"Result can close immediately.");
            after.Military.ActiveBattles.AddRange([next,next]);
            Assert(!Applied(),"Duplicate battle IDs became a disappearance.");
            after.Military.ActiveBattles.Clear();
            ticket.ActionId="another-order";
            Assert(!Applied(),"Unrelated ticket.");
            ticket.ActionId=cmd.ActionId;
            old.ViewerTurn.HasAcknowledgedPhase=true;
            Assert(!Applied(),"Native automatic acknowledgement credited to a player.");
            old.ViewerTurn.HasAcknowledgedPhase=false;
            old.BattleState=old.ViewerTurn.BattleState="DeploymentAcknowledge";
            Assert(!Applied() && !BattleActionPolicy.Evaluate(old,1,false).AllowedBattleCommands.Contains("ack"),
                "A transition confused with acknowledging the result.");
        });

        Run("A verified strike report can outlive visibility without exporting the cell or an invalid result phase",()=>
        {
            var v=TacticalView();
            var q=new PendingReportAck{Viewer=1,Turn=v.Meta.Turn,Action="ack_artillery_strike_result",
                Phase="Result",ReportId=new string('A',64),OwnParticipationVerified=true};
            v.Military.ReportAcknowledgements.Add(q);
            Assert(!FieldOperationRules.CurrentAck(v,q),"Result was offered before ResultAcknowledge.");
            q.Phase="ResultAcknowledge";
            Assert(FieldOperationRules.CurrentAck(v,q) && PlayerMissionReports.Panel(v).Contains(q.ReportId) &&
                !PlayerMissionReports.Panel(v).Contains("at ("),"A hidden affected report lost its acknowledgement or exposed its tile.");
            q.TileIndex=3;Assert(!FieldOperationRules.CurrentAck(v,q),"A fogged target retained its coordinates.");
            q.TileIndex=null;q.OwnParticipationVerified=null;
            Assert(!FieldOperationRules.CurrentAck(v,q),"An unauthenticated receipt was accepted.");
        });
    }
}
