using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMilitaryPreviewReceipt17Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Seat(bool active)
        {
            var v=FieldView(1);
            v.Meta.Turn=252;
            v.Meta.SandboxFrame=active?430:68;
            var actor=v.Military.OwnArmies.Single();
            actor.ArmyGuid=19367;
            actor.IsLocked=active;
            actor.OwnCondition=new(){IsLockedByBattle=active};
            var target=v.Military.VisibleForeignArmies.Single();
            target.ArmyGuid=24568;
            target.OwnerEmpireIndex=3;
            v.Meta.KnownFameStandings.Add(new(){EmpireIndex=0});
            v.Meta.KnownFameStandings.Add(new(){EmpireIndex=3});
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=target.ArmyGuid;
            if (active)
            {
                target.ViewerBattleSlot=0;
                v.Military.ActiveBattles.Add(new(){ViewerBattleSlot=0,ArenaSize=-1,
                    BattleState="ContenderRound",BattleTileIndex=1,BattleColumn=1,BattleRow=0});
            }
            return v;
        }

        static BattlePreviewRequestDto Request(EmpireCompleteHumanView v)=>new(){ArmyGuid=19367,TargetArmyGuid=24568,
            ExpectedGameId=v.Meta.GameId,ExpectedLoadId=v.Meta.LoadId,ExpectedTurn=252};
        static BattlePreviewDto Denied(EmpireCompleteHumanView v)=>new()
        {
            ViewerEmpireIndex=1,AttackerEmpireIndex=1,AttackerArmyGuid=19367,AttackerTileIndex=0,
            Turn=252,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,ResultFrame=429,
            DefenderGuid=24568,DefenderKind="Army",DefenderEmpireIndex=3,BattleTileIndex=2,
            Succeeded=true,IsValid=false,EngineValid=false,IsFinished=false,RequestStatus="Completed",
            UnavailableReason="InvalidTarget",Message="RequestBattlePreview returned IsValid=false."
        };
        static string Read(EmpireCompleteHumanView v,BattlePreviewDto r,EmpireCompleteHumanView? live)=>
            InspectionAndMetaToolHandler.PreviewRefusalContext(v,Request(v),r,
                _=>Task.FromResult(live),CancellationToken.None).GetAwaiter().GetResult();

        Run("T252 preview has a Boolean verdict and a separately observed battle lock",()=>
        {
            var v=Seat(false);
            var live=Seat(true);
            var p=Denied(v);
            p.PathResultStatus="Success";
            string verdict=InspectionAndMetaToolHandler.FormatBattlePreviewFailure(p).Text;
            Assert(verdict.Contains("IsValid=false") && !verdict.Contains("InvalidTarget") &&
                verdict.Contains("no rejection reason") && !verdict.Contains("ArmyLockedByBattle") &&
                verdict.Contains("IsFinished=false") && verdict.Contains("PathResultStatus=Success"),verdict);
            int calls=0;
            string Context()=>InspectionAndMetaToolHandler.PreviewRefusalContext(v,Request(v),p,
                _=>{calls++;return Task.FromResult<EmpireCompleteHumanView?>(live);},CancellationToken.None).GetAwaiter().GetResult();
            string facts=Context();
            Assert(calls==1 && facts.Contains("frame 430") && facts.Contains("IsLockedByBattle=True") &&
                facts.Contains("targetArmyId=24568") && facts.Contains("visible battle slot 0") &&
                facts.Contains("third-party observer") && facts.Contains("No active battle under your control") &&
                !facts.Contains("26264") && !facts.Contains("battleId=0") && !facts.Contains("ArmyLockedByBattle"),facts);
            p.ResultFrame=68;
            string initial=Context();
            Assert(calls==1 && initial.Contains("IsLockedByBattle=False") && !initial.Contains("battle slot"),initial);
        });

        Run("Preview fallback keeps the original seat and clocks even if refresh reuses its input",()=>
        {
            static EmpireCompleteHumanView Clocked(bool active){
                var x=Seat(active);
                x.Meta.IsAlive=true;
                x.Meta.SeatObservationSequence=active?25:24;
                x.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(active?25:24);
                return x;
            }
            var v=Clocked(false);
            var p=Denied(v);
            bool Input(string s)=>s.Contains("input snapshot T252 E1 F68 (preview F429)") &&
                s.Contains("IsLocked=False") && !s.Contains("IsLocked=True") && !s.Contains("24568");
            Assert(Read(v,p,Clocked(true)).Contains("IsLocked=True"),"Fresh view unavailable.");
            foreach(Action<EmpireCompleteHumanView> reject in new Action<EmpireCompleteHumanView>[]{
                x=>x.Meta.Turn++,x=>x.Meta.LoadId="another",x=>x.Meta.SandboxFrame=428,
                x=>x.Meta.SeatObservationSequence=null,x=>x.Meta.SeatObservationSequence=24,
                x=>x.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc,
                x=>x.Meta.WorldSeed=1,x=>x.Military.OwnArmies.Add(null!),x=>x.Military.ActiveBattles.Add(null!),
                x=>x.Military.VisibleForeignArmies.Add(null!),x=>x.Map.ExploredHexTiles.Add(null!)
            }){
                var after=Clocked(true); reject(after);
                Assert(Input(Read(v,p,after)),"Rejected observation crossed the request boundary.");
            }
            var reused=InspectionAndMetaToolHandler.PreviewRefusalContext(v,Request(v),p,_=>{
                v.Meta.SandboxFrame=430;
                v.Meta.Turn++;
                v.Military.OwnArmies.Single().IsLocked=true;
                return Task.FromResult<EmpireCompleteHumanView?>(v);
            },CancellationToken.None).GetAwaiter().GetResult();
            Assert(Input(reused),"The refresh callback mutated the input.");
        });

        Run("T252 context rejects stale, crossed, unverified or relocated attacker observations",()=>
        {
            var v=Seat(false);
            var p=Denied(v);
            var live=Seat(true);
            bool Exposed()=>Read(v,p,live).Contains("IsLockedByBattle") || Read(v,p,live).Contains("battle slot");
            live.Meta.EmpireIndex=3;
            Assert(!Exposed(),"Another player.");
            live.Meta.EmpireIndex=1;
            live.Meta.LoadId="other";
            Assert(!Exposed(),"Different save.");
            live.Meta.LoadId=v.Meta.LoadId;
            live.Meta.Turn++;
            Assert(!Exposed(),"Crossed turn.");
            live.Meta.Turn--;
            live.Meta.SandboxFrame=420;
            Assert(!Exposed(),"Observation predates the verdict.");
            live.Meta.SandboxFrame=430;
            live.Military.OwnArmies.Single().TileIndex=1;
            Assert(!Exposed(),"Actor moved.");
            live=Seat(true);
            p.DefenderGuid++;
            Assert(!Exposed(),"Other request.");
        });

        Run("A lost target or stale slot never gains a visible battle association",()=>
        {
            var v=Seat(false);
            var live=Seat(true);
            var p=Denied(v);
            var target=live.Military.VisibleForeignArmies.Single();
            var battle=live.Military.ActiveBattles.Single();
            string Facts()=>Read(v,p,live);
            live.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
            Assert(!Facts().Contains("24568") && Facts().Contains("IsLockedByBattle=True"),"Lost contact exposed.");
            live.Map.ExploredHexTiles[2].VisibilityState="LiveVisible";
            target.ViewerBattleSlot=1;
            Assert(!Facts().Contains("24568"),"Reassigned slot accepted.");
            target.ViewerBattleSlot=0;
            battle.IsFinished=true;
            Assert(!Facts().Contains("battle slot"),"Closed battle reported.");
            battle.IsFinished=false;
            live.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            Assert(!Facts().Contains("battle slot"),"Hidden contact surfaced an engagement.");
            live.Map.ExploredHexTiles[1].VisibilityState="LiveVisible";
            live.Military.ActiveBattles.Add(battle);
            Assert(!Facts().Contains("battle slot"),"Duplicate local slot.");
            live.Military.ActiveBattles.Clear();
            Assert(Facts().Contains("No active battle under your control") &&
                !Facts().Contains("battle slot"),"A lock was mistaken for a right to command a battle.");
        });

        Run("Independent queue, upgrade and heal flags cannot become a tactical order or a cause",()=>
        {
            var v=Seat(true);
            var own=v.Military.OwnArmies.Single();
            own.OwnCondition=null;
            own.HealFailureFlags="OtherArmyLockedByBattle";
            Assert(EnginePanelInspector.OwnBattleLock(v,own)=="","Generic or suffix lock became battle-specific.");
            own.UpgradeFailureFlags="Other|ArmyLockedByBattle";
            v.Settlements.Add(new(){SettlementGuid=42,TileIndex=0,ConstructionQueue={new(){FailureFlags="ConstructionInsideBattle"}}});
            string panel=EnginePanelInspector.InspectPanel(v,"military",null);
            Assert(panel.Contains("upgrade flag ArmyLockedByBattle") && !panel.Contains("heal flag ArmyLockedByBattle") &&
                panel.Contains("ConstructionInsideBattle") && panel.Contains("visible battle slot 0") &&
                panel.Contains("Observed battles (third party, no control)"),panel);
            Assert(EnginePanelInspector.OwnBattleLock(v,v.Military.VisibleForeignArmies.Single())=="","Foreign lock exposed.");
        });
    }
}
