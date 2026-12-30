using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static TurnNotificationDto EndNote(int me,int other) => new()
    {
        NotificationId=26,Turn=127,FirstSeenTurn=127,IsNewThisTurn=true,
        Category="BattleAftermath",DataType="BattleAftermathNotificationData",
        Fields={{"BattleGUID","99"},{"WasSiege","False"},{"NumberOfRounds","0"},
            {"AttackerEmpireIndex",me.ToString()},{"DefenderEmpireIndex",other.ToString()},
            {"AttackerResult","Victory"},{"AttackerDeadUnits","1"},{"AttackerUnits","3"},
            {"VictoryType","Extermination"},{"PrivateTest","MUST_NOT_RENDER"}}
    };

    private static void RunOrderReceiptTests(Action<string,Action> Run)
    {
        RunFieldBattleChoice19Tests(Run);
        Run("T300 engagement is verifiable after losing sight solely by an exact own submission",()=>
        {
            var a=FieldView();var z=FieldView();z.Meta.SandboxFrame++;
            z.Military.VisibleForeignArmies.Clear();z.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            var b=new BattleCompleteState{BattleGuid=99,IsAmbush=false,BattleState="Confirmation",AttackerEmpireIndex=1,
                DefenderEmpireIndex=2,AttackerMainArmyGuid=33,DefenderMainArmyGuid=0,
                ViewerTurn=new(){EmpireIndex=1,BattleState="Confirmation"}};
            z.Military.ActiveBattles.Add(b);
            var cmd=new GameActionCommandDto{ActionType="attack_target",
                Parameters=new(){{"attackerArmyGuid","33"},{"targetGuid","500"},{"targetTileIndex","2"}}};
            string token=Guid.NewGuid().ToString("N");
            var ticket=new GameActionResultDto{Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",SubmittedTargetTile=2,SubmittedTargetKind="Army",OrderType="OrderCreateBattle",EngagementReceipt=token};
            bool Applied()
            {
                var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,a,z);
                Assert(!result.Feedback.Contains(token),"Receipt echoed to the model.");
                return result.Outcome==OrderOutcomeKind.Applied;
            }
            Assert(!Applied(),"Inferred the target from one new battle.");
            b.OwnEngagementReceipt=token;
            Assert(Applied(),"Positive confirmation lost when strategic sight changed.");
            ticket.EngagementReceipt=Guid.NewGuid().ToString("N");Assert(!Applied(),"Another dispatch reused.");
            ticket.EngagementReceipt=token;ticket.OrderResponse="Pending";Assert(!Applied(),"Pending dispatch verified.");
            ticket.OrderResponse="Valid";ticket.IsTimeout=true;Assert(!Applied(),"Timeout verified.");
            ticket.IsTimeout=false;z.Meta.LoadId="other";Assert(!Applied(),"Load changed.");
            z.Meta.LoadId=a.Meta.LoadId;b.DefenderMainArmyGuid=88;Assert(!Applied(),"Wrong army.");
            b.DefenderMainArmyGuid=0;b.ViewerTurn.EmpireIndex=2;Assert(!Applied(),"Wrong participant.");
            b.ViewerTurn.EmpireIndex=1;b.DefenderEmpireIndex=3;Assert(!Applied(),"Wrong opponent.");
            b.DefenderEmpireIndex=2;z.Military.ActiveBattles.Add(new(){BattleGuid=101,OwnEngagementReceipt=token});
            Assert(!Applied(),"Ambiguous dispatch.");
            z.Military.ActiveBattles.RemoveAt(1);a.Military.ActiveBattles.Add(b);Assert(!Applied(),"Old battle.");
            a.Military.ActiveBattles.Clear();a.Map.ExploredHexTiles[2].VisibleArmyGuid=0;Assert(!Applied(),"No sight on dispatch.");
        });
        Run("Battle receipts are removed from defender, bystander and non-participating reports",()=>
        {
            foreach(int i in Enumerable.Range(0,4))
            {
                var v=FieldView(i);
                var b=new BattleCompleteState{BattleGuid=99,IsAmbush=false,BattleState="Confirmation",AttackerEmpireIndex=1,
                    DefenderEmpireIndex=2,AttackerMainArmyGuid=33,DefenderMainArmyGuid=555,
                    ViewerTurn=new(){EmpireIndex=i,BattleState="Confirmation"},OwnEngagementReceipt=Guid.NewGuid().ToString("N")};
                v.Military.ActiveBattles.Add(b);
                BattlefieldVisibility.Project(v);
                Assert((b.OwnEngagementReceipt!=null)==(i==1),"Receipt crossed the player's boundary.");
                if(i==1)
                {
                    Assert(b.DefenderMainArmyGuid==0,"Hidden army restored to verify a ticket.");
                    b.ViewerTurn=null;
                    BattlefieldVisibility.Project(v);
                    Assert(b.OwnEngagementReceipt==null,"No viewer participation.");
                }
            }
        });
        Run("A rapid field result needs the local submission token, pair, turn, load and a newly seen result",()=>
        {
            var a=FieldView();var z=FieldView();
            z.Meta.SandboxFrame++;
            var cmd=new GameActionCommandDto{ActionType="attack_target",
                Parameters=new(){{"attackerArmyGuid","33"},{"targetGuid","500"},{"targetTileIndex","2"}}};
            string token=Guid.NewGuid().ToString("N");
            var ticket=new GameActionResultDto{Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",SubmittedTargetTile=2,SubmittedTargetKind="Army",OrderType="OrderCreateBattle",EngagementReceipt=token};
            var note=EndNote(1,2);note.Fields["VictoryType"]="Retreat";
            z.EventsAndNotifications.RecentNotifications.Add(note);
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,a,z).Outcome==OrderOutcomeKind.Applied;
            Assert(!Applied(),"Unbound notification counted as an order.");
            note.EngagementReceipt=token;
            Assert(Applied(),"Matched order was lost.");
            ticket.OrderType="OrderGoToAndCreateBattle";Assert(!Applied(),"A different native order was accepted.");
            cmd.ActionType="goto_and_create_battle";Assert(Applied(),"Matched approach outcome was lost.");
            cmd.ActionType="create_battle";
            ticket.OrderType="OrderGoTo";Assert(!Applied(),"Unrelated movement ticket matched.");
            ticket.OrderType="OrderCreateBattle";
            z.Meta.LoadId="different";Assert(!Applied(),"Stale load.");
            z.Meta.LoadId=a.Meta.LoadId;
            ticket.IsTimeout=true;Assert(!Applied(),"Unconfirmed dispatch.");
            ticket.IsTimeout=false;
            a.Map.ExploredHexTiles[2].VisibleArmyGuid=0;Assert(!Applied(),"Missing original sight.");
            a.Map.ExploredHexTiles[2].VisibleArmyGuid=500;
            note.Fields["DefenderEmpireIndex"]="3";Assert(!Applied(),"Other participant.");
            note.Fields["DefenderEmpireIndex"]="2";
            a.EventsAndNotifications.RecentNotifications.Add(note);
            Assert(!Applied(),"Old result reused.");
        });
        Run("T300 closed battle window shows only the participating side, never an untrusted raw payload",()=>
        {
            foreach (int seat in Enumerable.Range(0,4))
            {
                var v=FieldView(seat);
                var note=EndNote(seat,(seat+1)%4);
                v.EventsAndNotifications.RecentNotifications.Add(note);
                string Panel()=>EnginePanelInspector.InspectPanel(v,"military","battle:99");
                Assert(Panel().Contains("losses=1/3") && !Panel().Contains("MUST_NOT_RENDER"),"Closed result missing or unsafe.");
                note.Fields["AttackerEmpireIndex"]=((seat+2)%4).ToString();
                Assert(!Panel().Contains("Victory"),"Third participant inferred.");
                note.Fields["AttackerEmpireIndex"]=seat.ToString();
                note.Fields["AttackerResult"]="Victory\nMUST_NOT_RENDER";
                Assert(!Panel().Contains("Victory"),"Untrusted field was echoed.");
                note.Fields["AttackerResult"]="Victory";
                v.EventsAndNotifications.RecentNotifications.Add(note);
                Assert(!Panel().Contains("Victory"),"Ambiguous result selected.");
            }
        });
        Run("A sortie result uses only this seat's observed siege, opponent, cell, load and prior notice counter",()=>
        {
            var cache=new ParticipantSites();
            var v=TacticalView(2);
            v.EventsAndNotifications.RecentNotifications.Add(EndNote(2,1));
            v.Military.ActiveSieges.Add(new(){BattleGuid=99,SiegeGuid=755,BesiegerEmpireIndex=2,DefenderEmpireIndex=3,
                TileIndex=14,Row=1,Column=2});
            cache.Observe("a",v);
            Assert(cache.Siege("a",2,99,2,3)==("(2,1#14)",26),"Missing prior combat site.");
            Assert(cache.Siege("a",3,99,2,3).Position==null && cache.Siege("a",2,99,2,0).Position==null &&
                cache.Siege("b",2,99,2,3).Position==null,"Reused site for a different session, seat or opponent.");
            v.Military.ActiveSieges[0].TileIndex=15;v.Military.ActiveSieges[0].Column=3;
            cache.Observe("a",v);
            Assert(cache.Siege("a",2,99,2,3).Position==null,"Conflicting site accepted.");
            cache.Observe("b",v);
            Assert(cache.Siege("b",2,99,2,3).Position=="(3,1#15)","Site not reset on load.");
        });
        Run("T25 sortie resolves Draw/None only from the matching seat and site, never a casualty heuristic",()=>
        {
            foreach (var me in new[]{0,2})
            {
                var v=FieldView(me);
                var n=EndNote(2,0);
                string side=me==2?"Attacker":"Defender";
                n.Fields.Clear();
                foreach (var (k,x) in new Dictionary<string,string>{
                    {"BattleGUID","2083"},{"WasSiege","True"},{"WasAmbush","False"},{"NumberOfRounds","1"},
                    {"AttackerEmpireIndex","2"},{"DefenderEmpireIndex","0"},{side+"Result","Draw"},
                    {side+"DeadUnits",me==0?"2":"0"},{side+"Units",me==0?"2":"4"},{"VictoryType","None"}})
                    n.Fields.Add(k,x);
                var notes=v.EventsAndNotifications.RecentNotifications;
                string category=me==2?"BattleWon":"BattleLost",place="(21,19#1465)";
                var verdict=new TurnNotificationDto{NotificationId=24,Turn=127,FirstSeenTurn=127,IsNewThisTurn=true,
                    Category=category,DataType=category+"NotificationData",Fields={{"OtherEmpireIndex",(2-me).ToString()},
                        {"IsAmbush","False"},{"IsSiege","True"},{"BattlePosition",place}}};
                notes.Add(verdict);notes.Add(n);
                var sites=new Dictionary<TurnNotificationDto,(string,int)>{{n,(place,23)}};
                string Render()
                {
                    ParticipantAftermath.LinkVerdicts(notes,me,v.Meta.Turn,sites);
                    return EnginePanelInspector.InspectPanel(v,"military","battle:2083");
                }
                Assert(Render().Contains(me==2?"Victory (your battle notification #24)":"Defeat (your battle notification #24)"),
                    "No seat-specific outcome.");
                Assert(!Render().Contains("1465"),"Combat site key escaped the join.");
                void Unknown()=>Assert(Render().Contains("outcome unconfirmed"),"False verdict.");
                sites[n]=("(22,19#1466)",23);Unknown();sites[n]=(place,24);Unknown();sites[n]=(place,23);
                verdict.Fields["IsSiege"]="False";Unknown();verdict.Fields["IsSiege"]="True";
                verdict.Fields["OtherEmpireIndex"]="1";Unknown();verdict.Fields["OtherEmpireIndex"]=(2-me).ToString();
                verdict.FirstSeenTurn=126;Unknown();verdict.FirstSeenTurn=127;
                verdict.NotificationId=27;Unknown();verdict.NotificationId=24;
                var second=EndNote(2,0);
                second.Fields["WasSiege"]="True";
                sites.Add(second,(place,23));Unknown();sites.Clear();sites[n]=(place,23);
                notes.Add(verdict);Unknown();notes.RemoveAt(2);
                notes.Remove(verdict);Unknown();
                v.Meta.EmpireIndex=1;
                Assert(!Render().Contains("closed"),"Summary crossed participant boundary.");
            }
        });
        Run("Receipt of own instant preference after closing requires the exact new participant result",()=>
        {
            var a=TacticalView();var z=FieldView();
            var old=a.Military.ActiveBattles.Single();
            old.BattleState=old.ViewerTurn.BattleState="Confirmation";old.CanHumanInstantResolve=true;old.AttackerConfirmationReady=false;old.ViewerTurn.CanRequestInstantResolveNow=true;
            z.Meta.SandboxFrame++;
            var cmd=new GameActionCommandDto{ActionType="instant_resolve_battle",Parameters=new(){{"battleGuid","99"}}};
            var ticket=new GameActionResultDto{Succeeded=true,OrderType="OrderBattleSetInstantResolve"};
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,a,z).Outcome==OrderOutcomeKind.Applied;
            Assert(!Applied(),"Disappearance verified the vote.");
            var note=EndNote(1,2);z.EventsAndNotifications.RecentNotifications.Add(note);
            Assert(Applied(),"Matching receipt lost.");
            ticket.IsTimeout=true;Assert(!Applied(),"Timeout verified a preference.");ticket.IsTimeout=false;
            a.EventsAndNotifications.RecentNotifications.Add(note);
            Assert(!Applied(),"Previous notification reused.");
        });
        Run("T25 sortie changes the tactical roles but never changes the siege identity",()=>
        {
            var a=TacticalView();var z=TacticalView();z.Meta.SandboxFrame++;
            var start=a.Military.ActiveBattles[0];
            start.BattleState=start.ViewerTurn.BattleState="Siege";
            start.AttackerEmpireIndex=2;start.DefenderEmpireIndex=1;start.ViewerTurn.ViewerRole="Defender";
            var end=z.Military.ActiveBattles[0];end.BattleState=end.ViewerTurn.BattleState="Confirmation";
            foreach(var v in new[]{a,z})
                v.Military.ActiveSieges.Add(new(){BattleGuid=99,SiegeGuid=100,ViewerRole="Defender",TileIndex=1,
                    BesiegerEmpireIndex=2,DefenderEmpireIndex=1,SiegeState=v==a?"WaitTurn":"Sortie",
                    CanLaunchSortie=true,WaitingForBesiegerFirstAction=false});
            var ticket=new GameActionResultDto{Succeeded=true,OrderType="OrderBattleLaunchCityAssault"};
            var cmd=new GameActionCommandDto{ActionType="manage_siege",Parameters=new(){{"battleGuid","99"},{"decision","sortie"}}};
            bool Ok()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,a,z).Outcome==OrderOutcomeKind.Applied;
            Assert(Ok(),"Correct sortie not verified.");
            z.Military.ActiveSieges[0].SiegeGuid=101;Assert(!Ok(),"Different siege confirmed.");
            z.Military.ActiveSieges[0].SiegeGuid=100;end.AttackerEmpireIndex=2;
            Assert(!Ok(),"Actor switch not confirmed.");
        });
        Run("T92 accepted assault stays verifiable with a hidden city center and the same engaged groups",()=>
        {
            var a=TacticalView();var z=TacticalView();z.Meta.SandboxFrame++;
            foreach (var v in new[]{a,z})
            {
                var b=v.Military.ActiveBattles[0];
                b.BattleState=b.ViewerTurn.BattleState=v==a?"Siege":"Confirmation";
                v.Military.ActiveSieges.Add(new(){BattleGuid=99,SiegeGuid=5049,ViewerRole="Besieger",TileIndex=-1,
                    SettlementGuid=0,BesiegerEmpireIndex=1,DefenderEmpireIndex=2,SiegeState=v==a?"WaitTurn":"Assault",
                    CanLaunchAssault=true,WaitingForBesiegerFirstAction=false});
            }
            var ticket=new GameActionResultDto{Succeeded=true,OrderType="OrderBattleLaunchCityAssault",PostOrderResponse="Valid"};
            var cmd=new GameActionCommandDto{ActionType="manage_siege",Parameters=new(){{"battleGuid","99"},{"decision","assault"}}};
            bool Ok()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,a,z).Outcome==OrderOutcomeKind.Applied;
            Assert(Ok(),"A hidden settlement prevented an otherwise fully bound phase transition.");
            ticket.IsTimeout=true;Assert(!Ok(),"Ambiguous ticket.");ticket.IsTimeout=false;
            var dest=z.Military.ActiveSieges.Single();
            dest.SiegeGuid++;Assert(!Ok(),"Another siege confirmed.");dest.SiegeGuid--;
            dest.SiegeDataStale=true;Assert(!Ok(),"Stale state confirmed.");dest.SiegeDataStale=false;
            a.Military.ActiveSieges.Single().TileIndex=4;dest.TileIndex=9;
            Assert(!Ok(),"Conflicting visible positions.");
        });
        Run("T25 closed surrender requires an exact notification pair, city control change and fresh ticket",()=>
        {
            var a=TacticalView();var z=FieldView();z.Meta.SandboxFrame++;
            var b=a.Military.ActiveBattles[0];b.BattleState=b.ViewerTurn.BattleState="Siege";
            b.AttackerEmpireIndex=2;b.DefenderEmpireIndex=1;b.ViewerTurn.ViewerRole="Defender";b.ViewerTurn.CanSurrenderNow=true;
            a.Military.ActiveSieges.Add(new(){BattleGuid=99,SiegeGuid=100,ViewerRole="Defender",TileIndex=1,SettlementGuid=7,
                BesiegerEmpireIndex=2,DefenderEmpireIndex=1,SiegeState="WaitTurn"});
            a.Settlements.Add(new(){SettlementGuid=7,TileIndex=1});
            var ticket=new GameActionResultDto{Succeeded=true,OrderType="OrderBattleSurrender"};
            var cmd=new GameActionCommandDto{ActionType="manage_siege",Parameters=new(){{"battleGuid","99"},{"decision","surrender"}}};
            bool Ok()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,a,z).Outcome==OrderOutcomeKind.Applied;
            z.EventsAndNotifications.RecentNotifications.Add(new(){NotificationId=8,Category="BattleLost",DataType="BattleLostNotificationData",
                IsNewThisTurn=true,Turn=127,FirstSeenTurn=127,Fields={{"OtherEmpireIndex","2"},{"IsSiege","True"},
                    {"IsRetreat","True"},{"BattlePosition","(1,0#1)"}}});
            Assert(!Ok(),"Retreat interpreted as a city transfer.");
            z.EventsAndNotifications.RecentNotifications.Add(new(){NotificationId=9,Category="CityOwnerChanged",DataType="CityOwnerChangedNotificationData",
                IsNewThisTurn=true,Turn=127,FirstSeenTurn=127,Fields={{"NewEmpireIndex","2"},{"TileIndex","1"},{"CityGUID","7"}}});
            Assert(Ok(),"Transfer confirmation lost.");
            ticket.IsTimeout=true;Assert(!Ok(),"Timeout inferred.");
            ticket.IsTimeout=false;z.EventsAndNotifications.RecentNotifications[1].Fields["CityGUID"]="8";
            Assert(!Ok(),"Other settlement accepted.");
        });
        Run("T194 submitted winner terms are pending for one recipient, not a concluded peace",()=>
        {
            var a=NegotiationView();var z=NegotiationView();z.Meta.SandboxFrame++;
            foreach(var v in new[]{a,z})v.Diplomacy.SurrenderPropositions.Add(new(){
                WinnerEmpireIndex=1,LoserEmpireIndex=2,EmpireToFill=1,IsForced=true,PoolAllocationIndex=3,ProposedAtTurn=v==a?-1:127,
                Status=v==a?"Draft":"Proposed",IncludedTerritoryIndices={3,40}});
            a.Diplomacy.MajorRelations[0].AvailableActions.Add(new(){Action="DeclareSurrender",CanAfford=true,IsAvailable=true});
            var cmd=new GameActionCommandDto{ActionType="configure_surrender_terms",
                Parameters=new(){{"otherEmpireIndex","2"},{"op","force"},{"submit","true"}}};
            var ticket=new GameActionResultDto{Succeeded=true,OrderType="OrderDiplomaticAction"};
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,a,z).Outcome!=OrderOutcomeKind.Applied,
                "Unreviewed surrender was marked submitted.");
            cmd.Parameters["review"]=SurrenderSelection.Review(a.Diplomacy.SurrenderPropositions[0]);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,a,z).Outcome!=OrderOutcomeKind.Applied,
                "A review of unconfirmed territory ids was sufficient to sign.");
            foreach (var v in new[]{a,z})
            {
                var terms=v.Diplomacy.SurrenderPropositions[0];
                terms.IncludedTermsComplete=true;
                foreach (var id in terms.IncludedTerritoryIndices)
                {
                    terms.TerritoryTerms.Add(new(){TerritoryIndex=id,Included=true});
                    if (!SocietyVisibility.Explored(v,id))v.Map.ExploredTerritories.Add(new(){TerritoryIndex=id});
                }
            }
            cmd.Parameters["review"]=SurrenderSelection.Review(a.Diplomacy.SurrenderPropositions[0]);
            var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,a,z);
            Assert(result.Outcome==OrderOutcomeKind.Applied && result.Feedback.Contains("War continues") &&
                MandatoryDecisionService.EvaluateSameTurnWakeUpItems(z).All(d=>d.Category!="ForcedSurrender"),"Forced the sender to respond.");
            z.Diplomacy.SurrenderPropositions[0].IncludedTerritoryIndices.Remove(40);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,a,z).Outcome!=OrderOutcomeKind.Applied,
                "Different territory list marked submitted.");
        });
    }
}
