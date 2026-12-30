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
    }
}
