using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSiegeParticipationTests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Board(bool second)
        {
            var v=new EmpireCompleteHumanView();var m=v.Meta;
            m.GameId="fixture";m.LoadId="demo";m.BridgeVersion="0.6.20";m.IsAlive=true;
            m.Turn=55;m.EmpireIndex=0;m.WorldWidth=8;m.WorldHeight=5;m.NumberOfMajorEmpires=4;
            m.SandboxFrame=second?28:25;m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
            m.SeatObservationSequence=second?31:25;
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[
                new(){TileIndex=10,Column=2,Row=1,TerritoryIndex=4,VisibilityState="LiveVisible",VisibleArmyGuid=74},
                new(){TileIndex=18,Column=2,Row=2,TerritoryIndex=4,
                    VisibilityState=second?"ExploredFogged":"LiveVisible",VisibleDistrictGuid=second?null:82,
                    DistrictName=second?"":"District_Test"}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=4,OwnerEmpireIndex=2}];
            v.Military.OwnArmies=[new(){ArmyGuid=74,OwnerEmpireIndex=0,TileIndex=10,Column=2,Row=1,ViewerBattleSlot=second?0:null,
                OwnCondition=new(){IsLockedByBattle=second,OwnRosterVerified=true},UnitsTotalCount=1,
                Units=[new(){UnitGuid=61,DefinitionName="Unit_Test"}]}];
            if(second){
                v.Military.ActiveBattles.Add(new(){BattleGuid=109,BattleState="Siege",BattleType="Siege",IsAmbush=false,
                    AttackerMainArmyGuid=74,AttackerEmpireIndex=0,DefenderEmpireIndex=2,BattleTileIndex=10,ViewerBattleSlot=0,
                    ViewerTurn=new(){EmpireIndex=0,ViewerRole="Attacker",OwnContenderVerified=true,OwnGroupRole="Attacker",BattleState="Siege"},
                    Report=new(){Available=true,SimulationBattleState="Siege",AttackerTileIndex=10,DefenderTileIndex=-1}});
                v.Military.ActiveSieges.Add(new(){SiegeGuid=110,BattleGuid=109,ViewerBattleSlot=0,BesiegingArmyGuids=[98,74],
                    MainBesiegerEmpireIndex=0,BesiegerEmpireIndex=0,DefenderEmpireIndex=2,ViewerRole="Besieger",IsVisibleToViewer=true,
                    BesiegerArmyGuid=98,SiegeDataStale=false});
            }
            return v;
        }
        var cmd=new GameActionCommandDto{ActionId="strike",ActionType="create_battle",
            Parameters=new(){{"attackerArmyGuid","74"},{"targetGuid","82"},{"useInstantResolve","false"}}};
        static GameActionResultDto Valid()=>new(){
            ActionId="strike",ActionType="create_battle",Succeeded=true,OrderType="OrderCreateBattle",
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            SubmittedTargetKind="MainBorough",SubmittedTargetTile=18,EngagementReceipt=new string('a',32)};
        const string mention="newly observed siege";
        run("Siege 193: visible participation does not prove a fogged target",()=>{
            var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,Valid(),Board(false),Board(true));
            Assert(result.Outcome==OrderOutcomeKind.PendingOrUnverified && result.Feedback.Contains(mention) &&
                result.Feedback.Contains("Your army 74") && result.Feedback.Contains("battle:109") &&
                result.Feedback.Contains("Do not repeat") && !result.Feedback.Contains("No matching active") &&
                !result.Feedback.Contains("82") && !result.Feedback.Contains("98") &&
                !result.Feedback.Contains("District_Test") && !result.Feedback.Contains(new string('a',32)),
                "Target, receipt or unsupported causal assertion.");
        });
        run("Siege 197: the same validated ticket is unique to this battle",()=>{
            var a=Board(false);var b=Board(true);var ticket=Valid();
            var battle=b.Military.ActiveBattles.Single();
            battle.OwnEngagementReceipt=ticket.EngagementReceipt;
            var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b);
            Assert(result.Outcome==OrderOutcomeKind.Applied && result.Feedback.Contains("battleId=109 (Siege)") &&
                !result.Feedback.Contains(ticket.EngagementReceipt) && !result.Feedback.Contains("82") &&
                result.Feedback.Contains("under fog"),"Unique proof was not recognized.");
            bool Denied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b).Outcome!=OrderOutcomeKind.Applied;
            b.Military.ActiveBattles.Add(new(){BattleGuid=501,OwnEngagementReceipt=ticket.EngagementReceipt});
            Assert(Denied(),"Reused receipt");b.Military.ActiveBattles.RemoveAt(1);
            a.Military.ActiveBattles.Add(new(){BattleGuid=491,OwnEngagementReceipt=ticket.EngagementReceipt});
            Assert(Denied(),"Existing receipt");a.Military.ActiveBattles.Clear();
            battle.ViewerTurn.OwnContenderVerified=false;
            Assert(Denied(),"No participant");battle.ViewerTurn.OwnContenderVerified=true;
            ticket.PostOrderResponseValue=null;Assert(Denied(),"No numeric post");ticket.PostOrderResponseValue=1;
            Assert(!Denied(),"Stable proof");
        });
        void Negative(string name,Action<EmpireCompleteHumanView,EmpireCompleteHumanView,GameActionResultDto> edit)
        {
            run("Siege 193: "+name,()=>{
                var before=Board(false);var after=Board(true);var ticket=Valid();
                edit(before,after,ticket);
                var r=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,before,after);
                Assert(r.Outcome!=OrderOutcomeKind.Applied && !r.Feedback.Contains(mention),"Unbound siege attribution");
            });
        }
        Negative("different order",(_,_,r)=>r.ActionId="unrelated");
        Negative("missing numeric result",(_,_,r)=>r.PostOrderResponseValue=null);
        Negative("wrong numeric result",(_,_,r)=>r.PostOrderResponseValue=0);
        Negative("error flags",(_,_,r)=>r.EngineFailureFlags=["late"]);
        Negative("missing reference",(_,_,r)=>r.EngagementReceipt=null!);
        Negative("missing scope",(_,v,_)=>v.Meta.LoadId="other");
        Negative("other frame order",(a,v,_)=>v.Meta.SandboxFrame=a.Meta.SandboxFrame);
        Negative("nonmonotone observation",(a,v,_)=>v.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence);
        Negative("different district",(a,_,_)=>a.Map.ExploredHexTiles[1].VisibleDistrictGuid=13);
        Negative("other territory",(_,v,_)=>v.Map.ExploredHexTiles[1].TerritoryIndex=8);
        Negative("duplicate target",(a,_,_)=>a.Map.ExploredHexTiles.Add(a.Map.ExploredHexTiles[1]));
        Negative("different defender",(_,v,_)=>v.Map.ExploredTerritories[0].OwnerEmpireIndex=1);
        Negative("duplicate record",(_,v,_)=>v.Military.ActiveSieges.Add(v.Military.ActiveSieges[0]));
        Negative("retired siege",(_,v,_)=>v.Military.ActiveSieges[0].SiegeDataStale=true);
        Negative("spectator",(_,v,_)=>v.Military.ActiveSieges[0].ViewerRole="Observer");
        Negative("unknown lock",(_,v,_)=>v.Military.OwnArmies[0].OwnCondition.IsLockedByBattle=null);
        Negative("other lock",(_,v,_)=>v.Military.OwnArmies[0].ViewerBattleSlot=1);
        Negative("prior engagement",(a,v,_)=>a.Military.ActiveBattles.Add(v.Military.ActiveBattles[0]));
        Negative("other actor",(_,v,_)=>v.Military.ActiveBattles[0].AttackerMainArmyGuid=98);
        Negative("duplicate actor",(_,v,_)=>v.Military.ActiveSieges[0].BesiegingArmyGuids.Add(74));
        Negative("absent actor",(_,v,_)=>v.Military.ActiveSieges[0].BesiegingArmyGuids.Remove(74));
        Negative("unknown owner",(_,v,_)=>v.Military.ActiveBattles[0].ViewerTurn.OwnContenderVerified=false);
        Negative("ambush",(_,v,_)=>v.Military.ActiveBattles[0].IsAmbush=true);
        Negative("unrelated receipt",(_,v,_)=>v.Military.ActiveBattles[0].OwnEngagementReceipt=new string('b',32));

        // Synthetic player DTOs only. The first listed besieger (98) may be a different army.
        static EmpireCompleteHumanView City(bool post,ulong lead=74,bool reportOnly=false)
        {
            var v=Board(post);
            v.Meta.EmpireGuid=900;
            v.Meta.KnownFameStandings=[new(){EmpireIndex=0,IsSelf=true,IsAlive=true},new(){EmpireIndex=2,IsAlive=true}];
            v.Diplomacy.NumberOfWars=1;
            var territory=v.Map.ExploredTerritories.Single();
            territory.SettlementGuid=400;
            territory.SettlementStatus="City";
            var site=v.Map.ExploredHexTiles[1];
            site.VisibilityState="LiveVisible";site.VisibleDistrictGuid=82;site.DistrictName="District_Test";
            v.Map.ExploredHexTiles.Add(new(){TileIndex=11,Column=3,Row=1,TerritoryIndex=4,
                VisibilityState="LiveVisible",VisibleArmyGuid=98});
            var own=v.Military.OwnArmies.Single();
            own.IsLocked=post;own.Units[0].MovementRatio=1f;
            v.Military.OwnArmies.Add(new(){ArmyGuid=98,OwnerEmpireIndex=0,TileIndex=11,Column=3,Row=1,
                IsLocked=post,ViewerBattleSlot=post?0:null,UnitsTotalCount=1,
                OwnCondition=new(){IsLockedByBattle=post,OwnRosterVerified=true},
                Units=[new(){UnitGuid=65,DefinitionName="Unit_Test"}]});
            v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=2;
            if(post)
            {
                var battle=v.Military.ActiveBattles.Single();
                battle.AttackerMainArmyGuid=lead;
                battle.BattleTileIndex=battle.Report.AttackerTileIndex=lead==98?11:10;
                battle.BattleColumn=lead==98?3:2;battle.BattleRow=1;
                battle.Report.DefenderTileIndex=18;
                if(reportOnly)
                {
                    own.ViewerBattleSlot=null;
                    battle.Report.Units.Add(new(){EmpireIndex=0,ArmyGuid=74,UnitGuid=61,BattleUnitGuid=71,
                        IsVisibleToViewer=true,TileIndex=10,Column=2,Row=1});
                }
                var siege=v.Military.ActiveSieges.Single();
                siege.SettlementGuid=400;siege.TileIndex=18;siege.Column=2;siege.Row=2;
                siege.SiegeState="WaitTurn";
            }
            BattlefieldVisibility.Project(v);
            Assert(BattleScope.IsSafe(v,new(){10,11,18},out var reason),"Synthetic city visibility: "+reason);
            return v;
        }
        static (GameActionCommandDto Cmd,GameActionResultDto Ticket) SelectCity(EmpireCompleteHumanView v,bool move=false)
        {
            var fields=new Dictionary<string,string>{{"armyId","74"},{"targetId","82"},{"mode",move?"move":"direct"}};
            fields.Add(move?"maxTurns":"useInstantResolve",move?"2":"false");
            Assert(HumankindArena.CliHost.ActionAvailabilityEvaluator.EvaluateToolAvailability("attack",v).IsAvailable,
                "Attack unavailable in synthetic war.");
            var pick=SimulationOrderToolHandler.TranslateToBridgeCommand("strike","attack",fields,v);
            Assert(pick.Error==null && pick.Cmd!=null,"Model selector failed.");
            var (orders,_)=CommandPreFlightSanitizer.SanitizeBatch(v,[pick.Cmd!]);
            var order=orders.Single();
            Assert(order.ActionType==(move?"goto_and_create_battle":"create_battle") &&
                order.Parameters["attackerArmyGuid"]=="74" && order.Parameters["targetGuid"]=="82" &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(order,v)==null,"Selection or preflight changed.");
            var ticket=Valid();
            ticket.SubmittedVisibleSettlement=400;
            ticket.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;
            ticket.ActionType=order.ActionType;
            ticket.OrderType=move?"OrderGoToAndCreateBattle":"OrderCreateBattle";
            return (order,ticket);
        }

        run("R285 visible siege: attendance alone cannot prove a direct or moving attack",()=>{
            foreach(bool move in new[]{false,true})
            foreach(bool reportOnly in new[]{false,true})
            foreach(ulong primary in new[]{74UL,98UL,0UL})
            {
                var a=City(false);var z=City(true,primary,reportOnly);
                var (order,ticket)=SelectCity(a,move);
                var battle=z.Military.ActiveBattles.Single();
                if(!move && primary==74)battle.OwnEngagementReceipt=ticket.EngagementReceipt;
                if(!move && primary==98)battle.OwnEngagementReceipt=new string('b',32);
                Assert(battle.AttackerMainArmyGuid==primary && battle.DefenderEmpireIndex==2 &&
                    z.Military.ActiveSieges.Single().BesiegerArmyGuid==98 &&
                    (reportOnly ? battle.Report.Units.Single().ArmyGuid==74 : z.Military.OwnArmies[0].ViewerBattleSlot==0),
                    "Missing group participant.");
                var r=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,order,ticket,a,z);
                Assert((primary==74 ? r.Outcome==OrderOutcomeKind.Applied &&
                    r.Feedback.StartsWith("Siege verified for army 74 in battleId=109 (Siege).") :
                    r.Outcome==OrderOutcomeKind.PendingOrUnverified && r.Feedback.StartsWith("Attack accepted. ") &&
                    r.Feedback.Contains("Do not repeat") && !r.Feedback.Contains("Siege verified")) &&
                    r.Feedback.Contains("[NEW ACTIVE BATTLE ALERT]") && !r.Feedback.Contains(ticket.EngagementReceipt) &&
                    !r.Feedback.Contains(new string('b',32)) && ticket.Succeeded && ticket.PostOrderResponseValue==1,
                    "Attendance credited or a valid siege lost.");
            }
        });
        run("R285 visible siege: stale, ambiguous and mismatched evidence stays unverified",()=>{
            var a=City(false);var (order,ticket)=SelectCity(a);
            void Refuse(Action<EmpireCompleteHumanView> edit)
            {
                var v=City(true);edit(v);
                var r=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,order,ticket,a,v);
                Assert(r.Outcome==OrderOutcomeKind.PendingOrUnverified && !r.Feedback.Contains("Siege verified") &&
                    !r.Feedback.Contains(ticket.EngagementReceipt) && !r.Feedback.Contains(new string('b',32)),
                    "Conflicting visible siege link.");
            }
            Refuse(v=>v.Military.ActiveBattles[0].OwnEngagementReceipt=new string('b',32));
            Refuse(v=>v.Military.ActiveBattles[0].IsFinished=true);
            Refuse(v=>v.Military.ActiveBattles[0].IsAmbush=true);
            Refuse(v=>v.Military.ActiveSieges[0].SiegeDataStale=true);
            Refuse(v=>v.Military.ActiveSieges.Add(v.Military.ActiveSieges[0]));
            Refuse(v=>v.Military.ActiveBattles.Add(new(){BattleGuid=401,OwnEngagementReceipt=ticket.EngagementReceipt}));
            Refuse(v=>v.EventsAndNotifications.RecentNotifications.Add(new(){EngagementReceipt=ticket.EngagementReceipt}));
            Refuse(v=>v.Meta.EmpireIndex=1);
            Refuse(v=>v.Meta.LoadId="second");
            Refuse(v=>v.Meta.SandboxFrame=a.Meta.SandboxFrame);
            Refuse(v=>v.Military.ActiveSieges[0].SettlementGuid=401);
            a.Map.ExploredHexTiles[1].VisibleDistrictGuid=83;
            Refuse(_=>{});
            a.Map.ExploredHexTiles[1].VisibleDistrictGuid=82;
            a.EventsAndNotifications.RecentNotifications.Add(new(){EngagementReceipt=ticket.EngagementReceipt});
            Refuse(_=>{});a.EventsAndNotifications.RecentNotifications.Clear();
            Refuse(v=>{
                var other=City(true,98,true).Military;
                other.ActiveBattles[0].BattleGuid=other.ActiveSieges[0].BattleGuid=402;
                v.Military.ActiveBattles.Add(other.ActiveBattles[0]);
                v.Military.ActiveSieges.Add(other.ActiveSieges[0]);
            });
            ticket.SubmittedTargetKind="District";
            Refuse(v=>v.Military.ActiveBattles[0].AttackerMainArmyGuid=98);
            ticket.SubmittedTargetKind="MainBorough";
            ticket.EngineFailureFlags=["invalid"];Refuse(_=>{});ticket.EngineFailureFlags=[];
            ticket.PostOrderResponseValue=0;
            var malformed=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,order,ticket,a,City(true));
            Assert(malformed.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                !malformed.Feedback.Contains("Attack accepted."),"Malformed ticket labelled accepted.");
            ticket.Succeeded=false;ticket.OrderResponse="Invalid";
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,order,ticket,a,City(true)).Outcome==
                OrderOutcomeKind.Failed,"Rejected order promoted.");
        });
        run("R285 visible siege: movement and explicit joining retain separate evidence",()=>{
            var a=City(false);var z=City(false);
            z.Meta.SandboxFrame=28;z.Meta.SeatObservationSequence=31;
            z.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc.AddSeconds(3);
            var (order,ticket)=SelectCity(a,true);
            z.Military.OwnArmies[0].GoToDestinationTileIndex=18;
            z.Military.OwnArmies[0].OwnCondition.HasGoToAction=true;
            var approach=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,order,ticket,a,z);
            Assert(approach.Outcome==OrderOutcomeKind.Applied && approach.Feedback.StartsWith("Approach queued") &&
                approach.Feedback.Contains("Combat has not been verified.") && !approach.Feedback.Contains("Siege verified"),
                "Movement lost or credited as combat.");
            a=City(true,98);z=City(true,98);
            a.Meta.SandboxFrame=25;a.Meta.SeatObservationSequence=25;
            a.Meta.CapturedAtUtc=z.Meta.CapturedAtUtc.AddSeconds(-3);
            a.Military.ActiveSieges.Single().BesiegingArmyGuids.Remove(74);
            var own=a.Military.OwnArmies[0];
            own.IsLocked=false;own.OwnCondition.IsLockedByBattle=false;own.ViewerBattleSlot=null;
            var join=new GameActionCommandDto{ActionId="reinforce",ActionType="join_battle",
                Parameters=new(){{"armyGuid","74"},{"battleGuid","109"}}};
            var ok=new GameActionResultDto{ActionId=join.ActionId,ActionType=join.ActionType,Succeeded=true,
                OrderType="OrderJoinBattle",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            var r=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,join,ok,a,z);
            Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback.StartsWith("Own army 74 joined battle 109."),
                "A participant must still verify an explicit join.");
        });
        run("R285 visible siege: positive contradiction survives refresh, missing lead can settle",()=>{
            var a=City(false);var (order,ticket)=SelectCity(a);
            var memory=new HashSet<SimulationOrderToolHandler.DisputedEngagement>();
            OrderOutcomeKind Read(EmpireCompleteHumanView v)=>
                SimulationOrderToolHandler.VerifyDuringReadback(0,order,ticket,a,v,memory).Outcome;
            var later=City(true);
            later.Meta.SandboxFrame++;later.Meta.SeatObservationSequence++;
            later.Meta.CapturedAtUtc=later.Meta.CapturedAtUtc.AddSeconds(1);
            Assert(Read(City(true,0))==OrderOutcomeKind.PendingOrUnverified && memory.Count==0 &&
                Read(later)==OrderOutcomeKind.Applied,"Missing lead poisoned subsequent evidence.");
            memory.Clear();
            Assert(Read(City(true,98))==OrderOutcomeKind.PendingOrUnverified && memory.Count==1 &&
                Read(later)==OrderOutcomeKind.PendingOrUnverified,"Later sample erased positive conflict.");
            var other=City(true);
            other.Meta.SandboxFrame=later.Meta.SandboxFrame;
            other.Meta.SeatObservationSequence=later.Meta.SeatObservationSequence;
            other.Meta.CapturedAtUtc=later.Meta.CapturedAtUtc;
            other.Military.ActiveSieges[0].BattleGuid=other.Military.ActiveBattles[0].BattleGuid=500;
            Assert(Read(other)==OrderOutcomeKind.Applied,"A different battle inherited a conflict.");
            order.ActionId=ticket.ActionId="independent";
            Assert(Read(later)==OrderOutcomeKind.Applied,"A new call inherited a conflict.");
            memory.Clear();
            var mismatch=City(true);
            mismatch.Military.ActiveBattles[0].OwnEngagementReceipt=new string('b',32);
            Assert(Read(mismatch)==OrderOutcomeKind.PendingOrUnverified && memory.Count==1 &&
                Read(later)==OrderOutcomeKind.PendingOrUnverified,"Receipt conflict lost at next observation.");
        });
    }
}
