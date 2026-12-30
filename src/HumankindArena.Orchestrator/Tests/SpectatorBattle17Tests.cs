using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSpectatorBattle17Tests(Action<string,Action> Run)
    {
        static BattleCompleteState Marker(EmpireCompleteHumanView v,int index,int tile) =>
            PublicBattleMarker.Create(v,index,"ContenderRound","Normal",tile,3,[tile,3],x=>x!=3);

        Run("Observed pins use only the current seat's visible native endpoints",()=>
        {
            var v=FieldView(0);
            var pin=Marker(v,7,0);
            Assert(pin?.BattleTileIndex==0 && pin.BattleGuid==0 && pin.NativeBattleIndex==7 &&
                pin.CurrentRound==null && pin.MaximumRoundCount==null && pin.ArenaSize==-1,
                "Corner origin or unknown rounds were lost.");
            Assert(PublicBattleMarker.Create(v,7,"ContenderRound","Normal",3,3,[1,3],_=>true)==null &&
                PublicBattleMarker.Create(v,7,"ContenderRound","Normal",1,2,[0],_=>true)==null &&
                PublicBattleMarker.Create(v,7,"ContenderRound","Normal",1,2,[1],_=>false)==null &&
                PublicBattleMarker.Create(v,7,"ContenderRound","Normal",1,-1,[1],_=>true)==null &&
                PublicBattleMarker.Create(v,7,"ResultAcknowledge","Normal",1,2,[1,2],_=>true)==null,
                "Fog, non-origin arena tile, invalid origin or closed battle produced a pin.");
            var a=PublicBattleMarker.Create(v,7,"ContenderRound","Normal",2,1,[1,2],_=>true);
            var b=PublicBattleMarker.Create(v,7,"ContenderRound","Normal",1,2,[1,2],_=>true);
            Assert(a.BattleTileIndex==1 && b.BattleTileIndex==1,"The anchor revealed which side attacked.");
        });

        Run("Multiple spectator slots cannot become command IDs, units, owners or hidden detail",()=>
        {
            var v=FieldView(0);
            v.Military.ActiveBattles=[Marker(v,4,1),Marker(v,9,2)];
            v.Military.VisibleForeignArmies[0].NativeBattleIndex=9;
            BattlefieldVisibility.Project(v);
            var pin=v.Military.ActiveBattles[0];
            bool Safe()=>BattleScope.IsSafe(v,[0,1,2]);
            Assert(Safe() && pin.NativeBattleIndex==null && pin.ViewerBattleSlot==0 &&
                v.Military.VisibleForeignArmies[0].ViewerBattleSlot==1 &&
                TacticalGuard.Find(v,0)==null && !TacticalGuard.Participant(pin,0) &&
                MandatoryDecisionService.GetBattleHardLockBattles(v).Count==0,"Public slot became a control.");
            pin.BattleGuid=45641; Assert(!Safe(),"Native handle.");pin.BattleGuid=0;
            pin.CurrentRound=0;Assert(!Safe(),"Absolute round.");pin.CurrentRound=null;
            pin.MaximumRoundCount=18;Assert(!Safe(),"Internal round cap.");pin.MaximumRoundCount=null;
            pin.DefenderEmpireIndex=1;Assert(!Safe(),"Side ownership.");pin.DefenderEmpireIndex=-1;
            pin.IsAmbush=false;Assert(!Safe(),"Private flag.");pin.IsAmbush=null;
            pin.BattleUnits.Add(new(){IsVisibleToViewer=true,TileIndex=1,Column=1,Row=0,EmpireIndex=1});
            Assert(!Safe(),"Pawn leaked.");pin.BattleUnits.Clear();
            pin.Report=new(); Assert(!Safe(),"Report leaked.");pin.Report=null;
            pin.Reinforcements.Add(new()); Assert(!Safe(),"Join status leaked.");pin.Reinforcements.Clear();
            pin.ViewerBattleSlot=1; Assert(!Safe(),"Alias collision.");pin.ViewerBattleSlot=0;
            Assert(Safe() && !BattleScope.IsSafe(v,[0,2]),"The endpoint lost live contact.");
            v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            BattlefieldVisibility.Project(v);
            Assert(v.Military.ActiveBattles.Count==1 && v.Military.ActiveBattles[0].BattleTileIndex==2 &&
                v.Military.VisibleForeignArmies[0].ViewerBattleSlot==0,"Fog or slot remapping failed.");
        });

        // Use the bridge's real local-slot projection, including a zero-id public pin.
        // A second fight at the same place is not sufficient to identify the target.
        static (OrderOutcomeKind Outcome,string Feedback) CheckPin(string action,bool pinFirst,string shape,
            Action<EmpireCompleteHumanView,EmpireCompleteHumanView,GameActionCommandDto,GameActionResultDto>? readMore=null)
        {
            var a=FieldView();var z=FieldView();
            foreach(var v in new[]{a,z})
            {
                v.Meta.BridgeVersion="0.6.20";
                var own=v.Military.OwnArmies.Single(x=>x.ArmyGuid==33);
                own.TileIndex=own.Column=1;own.Row=0;
                v.Map.ExploredHexTiles[1].VisibleArmyGuid=33;
                v.Military.VisibleForeignArmies.Single().OwnerEmpireIndex=72;
            }
            z.Meta.SandboxFrame++;
            bool same=shape=="same";
            var foe=z.Military.VisibleForeignArmies.Single();
            var mine=z.Military.OwnArmies.Single(x=>x.ArmyGuid==33);
            mine.NativeBattleIndex=12;
            foe.NativeBattleIndex=shape.StartsWith("missing",StringComparison.Ordinal)?(int?)null:(same?12:84);
            var pin=Marker(z,84,2);
            var fight=new BattleCompleteState{
                BattleGuid=901,NativeBattleIndex=12,BattleState="Confirmation",BattleType="Normal",
                CurrentRound=-1,IsAmbush=false,AttackerEmpireIndex=1,AttackerMainArmyGuid=33,
                DefenderEmpireIndex=same?72:71,DefenderMainArmyGuid=same?500UL:501UL,
                BattleTileIndex=1,BattleColumn=1,BattleRow=0,
                ViewerTurn=new(){EmpireIndex=1,ViewerRole="Attacker",OwnGroupRole="Attacker",
                    BattleState="Confirmation",OwnContenderVerified=true,CurrentTurn=0,PlayerControlEnabled=true}};
            z.Military.ActiveBattles=[fight,pin];
            if(pinFirst)z.Military.ActiveBattles.Reverse();
            BattlefieldVisibility.Project(z);
            Assert(BattleScope.IsSafe(z,[0,1,2]) && PublicBattleMarker.IsCurrent(z,pin) &&
                pin.BattleGuid==0 && pin.ViewerTurn==null && pin.NativeBattleIndex==null &&
                fight.DefenderMainArmyGuid==0 && fight.DefenderEmpireIndex==-1 && fight.OwnEngagementReceipt==null &&
                fight.ViewerBattleSlot!=pin.ViewerBattleSlot && mine.ViewerBattleSlot==fight.ViewerBattleSlot &&
                foe.ViewerBattleSlot==(shape.StartsWith("missing",StringComparison.Ordinal)?null:
                    same?fight.ViewerBattleSlot:pin.ViewerBattleSlot),"Unexpected seat projection.");
            var cmd=new GameActionCommandDto{ActionId="pin-case",ActionType=action,
                Parameters=new(){{"attackerArmyGuid","33"},{"targetGuid","500"}}};
            bool move=action=="goto_and_create_battle";
            if(move)cmd.Parameters["maxTurns"]="1";else cmd.Parameters["useInstantResolve"]="false";
            var ticket=new GameActionResultDto{Succeeded=true,ActionId=cmd.ActionId,ActionType=action,
                OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                SubmittedTargetTile=2,SubmittedTargetKind="Army",EngagementReceipt="0123456789abcdef0123456789abcdef",
                OrderType=move?"OrderGoToAndCreateBattle":"OrderCreateBattle"};
            if(shape=="missing-wrong-army")fight.AttackerMainArmyGuid=34;
            if(shape=="missing-stale")z.Meta.SandboxFrame=a.Meta.SandboxFrame;
            if(shape=="missing-no-contact")a.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            var result=Tools.SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,a,z);
            Assert(pin.BattleGuid==0 && pin.ViewerTurn==null && fight.DefenderMainArmyGuid==0 &&
                fight.OwnEngagementReceipt==null && !result.Feedback.Contains(ticket.EngagementReceipt) &&
                !result.Feedback.Contains("battleId=\"0\"") && !result.Feedback.Contains("ViewerBattleSlot"),
                "A public observation was mutated or exposed as a command handle.");
            readMore?.Invoke(a,z,cmd,ticket);
            return result;
        }

        Run("A current contact in another public slot vetoes a masked field match in either slot order",()=>
        {
            foreach(string action in new[]{"attack_target","create_battle","goto_and_create_battle"})
            foreach(bool first in new[]{true,false})
            {
                var result=CheckPin(action,first,"other");
                Assert(result.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                    result.Feedback.StartsWith("No matching engagement has been verified.",StringComparison.Ordinal) &&
                    !result.Feedback.Contains("Engagement verified for army"),"A public slot conflict confirmed a field attack.");
            }
        });

        Run("An unrelated pin cannot decide a matching field attack or rescue an unbound one",()=>
        {
            foreach(bool first in new[]{true,false})
            {
                var result=CheckPin("create_battle",first,"same");
                Assert(result.Outcome==OrderOutcomeKind.Applied &&
                    result.Feedback.StartsWith("Engagement verified for army 33 in battleId=901",StringComparison.Ordinal),
                    "A public pin with no link to the selected target suppressed the matching battle.");
                foreach(string shape in new[]{"missing-wrong-army","missing-stale","missing-no-contact"})
                    Assert(CheckPin("create_battle",first,shape).Outcome==OrderOutcomeKind.PendingOrUnverified,
                        "Missing target slot promoted an unverified engagement.");
            }
        });

        Run("R278 a disappearing public conflict cannot verify the same masked battle on a later read",()=>
        {
            foreach(string action in new[]{"attack_target","create_battle","goto_and_create_battle"})
            foreach(bool first in new[]{true,false})
                CheckPin(action,first,"other",(a,conflict,cmd,ticket)=>
                {
                    var disputed=new HashSet<Tools.SimulationOrderToolHandler.DisputedEngagement>();
                    var hidden=Later(conflict,1,"masked");
                    // A single late page cannot tell that there was a previous contradiction.
                    Assert(Tools.SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,a,hidden)
                        .Outcome==OrderOutcomeKind.Applied,"The single-page control did not exercise the fallback.");
                    int reads=0;
                    var exact=Later(conflict,2,"matched");
                    var last=Tools.SimulationOrderToolHandler.PollNextFrameOrderAsync(
                        1,cmd,ticket,a,conflict,(_,_)=>Task.FromResult(++reads==1?hidden:exact),
                        ()=>false,CancellationToken.None,disputes:disputed).GetAwaiter().GetResult();
                    Assert(reads==2 && ReferenceEquals(last,exact) && disputed.Count==1 &&
                        Tools.SimulationOrderToolHandler.VerifyDuringReadback(1,cmd,ticket,a,last,disputed)
                            .Outcome==OrderOutcomeKind.Applied,"The poll either trusted a missing slot or lost the real pair.");
                });
        });

        Run("R278 a masked match cannot outrun a prior contradiction or suppress a later bound receipt",()=>
        {
            foreach(string prior in new[]{"slot","other-lead","other-target","other-owner"})
                CheckPin("create_battle",true,"other",(a,z,cmd,ticket)=>
                {
                    var disputed=new HashSet<Tools.SimulationOrderToolHandler.DisputedEngagement>();
                    (OrderOutcomeKind Outcome,string Feedback) Read(EmpireCompleteHumanView v) =>
                        Tools.SimulationOrderToolHandler.VerifyDuringReadback(1,cmd,ticket,a,v,disputed);
                    var conflict=prior=="slot"?z:Later(z,1,prior);
                    Assert(Read(conflict).Outcome==OrderOutcomeKind.PendingOrUnverified && disputed.Count==1,
                        "The prior contradiction was not observed.");
                    var hidden=Later(z,2,"masked");
                    var repeated=Read(hidden);
                    Assert(repeated.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                        repeated.Feedback.StartsWith("No matching engagement has been verified.",StringComparison.Ordinal) &&
                        !repeated.Feedback.Contains(ticket.EngagementReceipt) && !repeated.Feedback.Contains("ViewerBattleSlot") &&
                        !repeated.Feedback.Contains("battleId=\"0\""),"A masked reading reused or disclosed a prior contact.");
                    var receipt=Read(Later(z,3,"token"));
                    Assert(receipt.Outcome==OrderOutcomeKind.Applied && !receipt.Feedback.Contains(ticket.EngagementReceipt),
                        "A matching own receipt failed or escaped into player text.");
                    var otherBattle=Later(z,4,"masked");
                    otherBattle.Military.ActiveBattles.Single().BattleGuid=902;
                    Assert(Read(otherBattle).Outcome==Tools.SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                        1,cmd,ticket,a,otherBattle).Outcome,"A different battle inherited this conflict.");
                    cmd.ActionId=ticket.ActionId="new-order";
                    var fresh=Later(z,5,"masked");
                    Assert(Read(fresh).Outcome==Tools.SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                        1,cmd,ticket,a,fresh).Outcome,"A different order inherited this conflict.");
                });
        });

        static EmpireCompleteHumanView Later(EmpireCompleteHumanView z,int delta,string shape)
        {
            var page=FieldView();
            page.Meta.BridgeVersion=z.Meta.BridgeVersion;
            page.Meta.SandboxFrame=z.Meta.SandboxFrame+delta;
            var own=page.Military.OwnArmies.Single();
            own.Column=own.TileIndex=1;own.Row=0;own.ViewerBattleSlot=0;
            own.IsLocked=true;own.OwnCondition=new(){IsLockedByBattle=true};
            page.Map.ExploredHexTiles[1].VisibleArmyGuid=own.ArmyGuid;
            var battle=new BattleCompleteState{
                BattleGuid=901,ViewerBattleSlot=0,BattleState="Confirmation",BattleType="Normal",
                CurrentRound=-1,IsAmbush=false,AttackerEmpireIndex=1,AttackerMainArmyGuid=33,
                DefenderEmpireIndex=-1,DefenderMainArmyGuid=0,BattleTileIndex=1,BattleColumn=1,BattleRow=0,
                ViewerTurn=new(){EmpireIndex=1,ViewerRole="Attacker",OwnGroupRole="Attacker",
                    BattleState="Confirmation",OwnContenderVerified=true,CurrentTurn=0,PlayerControlEnabled=true}};
            page.Military.ActiveBattles.Add(battle);
            if(shape is "matched" or "other-target")
            {
                var contact=page.Military.VisibleForeignArmies.Single();
                contact.ViewerBattleSlot=0;
                contact.OwnerEmpireIndex=battle.DefenderEmpireIndex=72;
                contact.ArmyGuid=battle.DefenderMainArmyGuid=shape=="matched"?500UL:501UL;
                page.Map.ExploredHexTiles[2].VisibleArmyGuid=contact.ArmyGuid;
            }
            else
            {
                page.Military.VisibleForeignArmies.Clear();
                page.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
                if(shape=="other-owner")battle.DefenderEmpireIndex=2;
                if(shape=="other-lead")battle.AttackerMainArmyGuid=34;
                if(shape=="token")
                {
                    battle.DefenderEmpireIndex=72;
                    battle.OwnEngagementReceipt="0123456789abcdef0123456789abcdef";
                }
            }
            if(battle.DefenderEmpireIndex==72)page.Diplomacy.KnownMinorFactions.Add(new(){MinorEmpireIndex=72});
            BattlefieldVisibility.Project(page);
            Assert(BattleScope.IsSafe(page,[0,1,2]),"Unexpected later battle projection.");
            return page;
        }

        Run("A raw third-party battle does not become a pin by exposing a pawn or a fallback position",()=>
        {
            var v=FieldView(0);
            var bad=Marker(v,8,1);
            bad.BattleGuid=45641;
            bad.CurrentRound=1;
            bad.DefenderEmpireIndex=1;
            bad.BattleUnits.Add(new(){IsVisibleToViewer=true,TileIndex=1,Column=1,Row=0,EmpireIndex=1});
            v.Military.ActiveBattles.Add(bad);
            v.Military.VisibleForeignArmies[0].NativeBattleIndex=8;
            BattlefieldVisibility.Project(v);
            Assert(v.Military.ActiveBattles.Count==0 && v.Military.VisibleForeignArmies[0].ViewerBattleSlot==null,
                "An unverified row was promoted to a seat pin.");
        });

        Run("A compact probe drops observer coordinates and leaves the cached map and participant intact",()=>
        {
            var v=FieldView(0);
            var own=new BattleCompleteState{BattleGuid=54,AttackerEmpireIndex=0,BattleState="Confirmation",NativeBattleIndex=9};
            v.Military.ActiveBattles=[Marker(v,4,1),own];
            BattlefieldVisibility.Project(v);
            var slim=FieldView(0);
            slim.Map.HexTilesIncluded=false;
            slim.Map.ExploredHexTiles.Clear();
            slim.Military=v.Military;
            Assert(!PublicBattleMarker.CompactSafe(slim),"An unredacted pin crossed the map-free boundary.");
            slim.Military=PublicBattleMarker.WithoutPinLocations(v.Military);
            Assert(PublicBattleMarker.CompactSafe(slim) && slim.Military.ActiveBattles[0].BattleTileIndex==-1 &&
                v.Military.ActiveBattles[0].BattleTileIndex==1 && slim.Military.ActiveBattles[1]==own &&
                own.ViewerBattleSlot==1 && slim.Military.OwnArmies==v.Military.OwnArmies,
                "The compact branch lost identity or damaged the full observation.");
            slim.Military.ActiveBattles[0].BattleGuid=45641;
            Assert(!PublicBattleMarker.CompactSafe(slim),"A hidden handle crossed the compact boundary.");
        });

        Run("Map, panel, lock notices and the turn prompt use a local observation without an order target",()=>
        {
            var v=FieldView(0);
            v.Military.ActiveBattles.Add(Marker(v,4,1));
            BattlefieldVisibility.Project(v);
            string panel=EnginePanelInspector.InspectPanel(v,"military",null);
            string map=LiveMapDatabase.ExecuteMapPins(v,"military",null);
            string telemetry=EnginePanelInspector.FormatBattleTelemetryLine(v.Military.ActiveBattles.Single(),v);
            string notices=string.Join(" ",MandatoryDecisionService.EvaluateMultiTurnDeferrableNotices(v));
            foreach(var text in new[]{panel,map,telemetry,notices})
                Assert(text.Contains("battle slot 0",StringComparison.OrdinalIgnoreCase) && !text.Contains("battleId=0") &&
                    !text.Contains("battleId=\"0\"") && !text.Contains("battle:0") && !text.Contains("ViewerBattleSlot"),text);
        });
    }
}
