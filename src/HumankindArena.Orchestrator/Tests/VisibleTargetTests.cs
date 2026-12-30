using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunVisibleTargetTests(Action<string,Action> run)
    {
        static (EmpireCompleteHumanView view,BattlePreviewRequestDto q,BattlePreviewDto r) Grid()
        {
            var v=new EmpireCompleteHumanView();var m=v.Meta;
            m.IsAlive=true;m.GameId="grid";m.LoadId="fresh";m.Turn=4;m.EmpireIndex=0;m.NumberOfMajorEmpires=4;
            m.WorldWidth=10;m.WorldHeight=5;m.BridgeVersion="0.6.20";m.SandboxFrame=10;
            m.SeatObservationSequence=6;m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(30);
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[
                new(){TileIndex=11,Row=1,Column=1,VisibilityState="LiveVisible",VisibleArmyGuid=41,TerritoryIndex=5},
                new(){TileIndex=12,Row=1,Column=2,VisibilityState="LiveVisible",VisibleArmyGuid=42,VisibleDistrictGuid=43,
                    TerritoryIndex=5,DistrictName="Extension_Base_Science"}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=5,OwnerEmpireIndex=2}];
            v.Military.OwnArmies=[new(){ArmyGuid=41,OwnerEmpireIndex=0,TileIndex=11,Column=1,Row=1,OwnCondition=new(){OwnRosterVerified=true}}];
            v.Military.VisibleForeignArmies=[new(){ArmyGuid=42,OwnerEmpireIndex=2,TileIndex=12,Column=2,Row=1}];
            return (v,new(){ExpectedGameId="grid",ExpectedLoadId="fresh",ExpectedTurn=4,ArmyGuid=41,TargetTileIndex=12},
                new(){GameId="grid",LoadId="fresh",Turn=4,ViewerEmpireIndex=0,ResultFrame=10,
                    Succeeded=false,IsValid=false,UnavailableReason="AmbiguousTarget"});
        }
        static (EmpireCompleteHumanView v,BattlePreviewRequestDto q,BattlePreviewDto r) DenialGrid()
        {
            var (v,q,r)=Grid();
            v.Meta.EmpireGuid=567;v.Meta.IsReady=false;
            var a=v.Military.OwnArmies.Single();
            a.IsLocked=false;a.OwnCondition.IsLockedByBattle=false;
            a.UnitsTotalCount=1;a.Units=[new(){UnitGuid=70,MovementRatio=1,MovementRatioExact=1m}];
            q.TargetTileIndex=-1;q.TargetArmyGuid=42;
            r.Succeeded=true;r.RequestStatus="Completed";r.EngineValid=false;r.IsFinished=false;r.UnavailableReason="";
            r.AttackerArmyGuid=41;r.AttackerEmpireIndex=0;r.AttackerTileIndex=11;r.AttackerPositionTileIndex=11;
            r.DefenderEmpireIndex=2;r.DefenderKind="Army";r.DefenderGuid=42;r.AttackerIsAdjacent=true;
            r.BattleTileIndex=12;r.BattleColumn=2;r.BattleRow=1;
            r.TargetSelector="targetArmyId";r.DirectPreviewStatus="EngineInvalid";r.ApproachPreviewStatus="Omitted";
            return (v,q,r);
        }

        static string Context(EmpireCompleteHumanView v,BattlePreviewRequestDto q,BattlePreviewDto r)=>
            InspectionAndMetaToolHandler.PreviewRefusalContext(v,q,r,
                _=>Task.FromResult<EmpireCompleteHumanView?>(null),CancellationToken.None).GetAwaiter().GetResult();

        run("R281 direct denial explains shared tiles without diagnosing a district or changing the selector",()=>{
            var (v,q,r)=DenialGrid();
            var error=InspectionAndMetaToolHandler.FormatBattlePreviewFailure(r);
            var text=Context(v,q,r);
            Assert(error.ErrorCode=="BattlePreviewUnavailable" && error.Text.Contains("no rejection reason") &&
                error.Text.Contains("No order was sent.") && text.Contains("Coordinates can be ambiguous.") &&
                text.Contains("select targetArmyId or targetDistrictId alone.") && text.Contains("Cause unknown.") &&
                !text.Contains("check the district/city tile instead") && !text.Contains("rejects direct") &&
                !text.Contains("targetDistrictId=") && !text.Contains("cityId") &&
                !r.IsValid && r.EngineValid==false && q.TargetArmyGuid==42 && q.TargetDistrictGuid==0 &&
                q.TargetTileIndex==-1,"A selector is not a rejection reason or a replacement target.");
        });
        void NoPair(string label,Action<EmpireCompleteHumanView,BattlePreviewRequestDto,BattlePreviewDto> change)
        {
            run("R281 no mixed preview selector cue for "+label,()=>{
                var (v,q,r)=DenialGrid();change(v,q,r);
                string text=Context(v,q,r);
                Assert(!text.Contains("targetDistrictId") && !text.Contains("rejects direct") &&
                    !text.Contains("check the district/city tile instead") && !text.Contains("PRIVATE_DISTRICT") &&
                    !text.Contains("ransack/steal_territory"),"Unsupported advice: "+label);
            });
        }
        NoPair("roster without map marker",(v,_,_)=>v.Map.ExploredHexTiles[1].VisibleArmyGuid=0);
        NoPair("wrong army pin",(v,_,_)=>v.Map.ExploredHexTiles[1].VisibleArmyGuid=49);
        NoPair("fogged contact",(v,_,_)=>{
            v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            v.Map.ExploredHexTiles[1].DistrictName="Extension_PRIVATE_DISTRICT";
        });
        NoPair("hidden occupant",(v,_,_)=>{
            v.Military.VisibleForeignArmies[0].IsInvisible=true;
            v.Map.ExploredHexTiles[1].DistrictName="Extension_PRIVATE_DISTRICT";
        });
        NoPair("two occupants",(v,_,_)=>v.Military.VisibleForeignArmies.Add(v.Military.VisibleForeignArmies[0]));
        NoPair("repeated visible pin",(v,_,_)=>v.Map.ExploredHexTiles[0].VisibleArmyGuid=42);
        NoPair("unresolved name only",(v,_,_)=>v.Map.ExploredHexTiles[1].VisibleDistrictGuid=null);
        NoPair("wrong owner",(v,_,_)=>v.Map.ExploredTerritories[0].OwnerEmpireIndex=3);
        NoPair("own territory",(v,_,_)=>v.Map.ExploredTerritories[0].OwnerEmpireIndex=0);
        NoPair("camp",(v,_,_)=>v.Map.ExploredHexTiles[1].DistrictName="Extension_CampCenter");
        NoPair("district aliases army",(v,_,_)=>v.Map.ExploredHexTiles[1].VisibleDistrictGuid=42);
        NoPair("unknown origin marker",(v,_,_)=>v.Map.ExploredHexTiles[0].VisibleArmyGuid=0);
        NoPair("incomplete own roster",(v,_,_)=>v.Military.OwnArmies[0].UnitsTotalCount=2);
        NoPair("own locked",(v,_,_)=>v.Military.OwnArmies[0].IsLocked=true);
        NoPair("district aliases attacker",(v,_,_)=>v.Map.ExploredHexTiles[1].VisibleDistrictGuid=41);
        NoPair("active battle slot",(v,_,_)=>v.Military.VisibleForeignArmies[0].ViewerBattleSlot=0);
        NoPair("ready seat",(v,_,_)=>v.Meta.IsReady=true);
        NoPair("other request",(_,q,_)=>q.TargetArmyGuid=45);
        NoPair("mixed selectors",(_,q,_)=>q.TargetTileIndex=12);
        NoPair("crossed seat",(_,_,r)=>r.ViewerEmpireIndex++);
        NoPair("different load",(_,_,r)=>r.LoadId="other");
        NoPair("stale result",(_,_,r)=>r.ResultFrame=9);
        NoPair("unavailable refresh",(_,_,r)=>r.ResultFrame=11);
        NoPair("unknown clock",(v,_,_)=>v.Meta.SeatObservationSequence=null);
        NoPair("unbound coordinates",(_,_,r)=>{r.BattleColumn=-1;r.BattleRow=-1;});
        NoPair("routed inquiry",(_,q,_)=>q.Approach=new(){MaxTurns=3});
        NoPair("different attack origin",(_,_,r)=>r.AttackerPositionTileIndex=13);
        NoPair("withheld approach",(_,_,r)=>{
            r.Succeeded=false;r.EngineValid=null;r.IsFinished=null;r.UnavailableReason="ApproachUnavailable";
        });
        run("R281 standing on a camp does not imply another available order",()=>{
            var (v,q,r)=DenialGrid();
            q.TargetArmyGuid=0;q.TargetDistrictGuid=43;r.TargetSelector="targetDistrictGuid";
            r.DefenderKind="District";r.DefenderGuid=43;r.AttackerIsAdjacent=false;
            r.BattleTileIndex=11;r.BattleColumn=1;r.BattleRow=1;
            v.Map.ExploredHexTiles[1].VisibleDistrictGuid=null;
            var h=v.Map.ExploredHexTiles[0];h.VisibleDistrictGuid=43;h.DistrictName="Extension_CampCenter";
            var text=Context(v,q,r);
            Assert(text.Contains("same tile") && !text.Contains("ransack") && !text.Contains("steal_territory") &&
                !text.Contains("targetDistrictId"),"Same cell is not authorization.");
        });

        static string Feedback(EmpireCompleteHumanView v,BattlePreviewRequestDto q,BattlePreviewDto r)=>
            InspectionAndMetaToolHandler.AmbiguousPreviewHelp(v,0,4,q,r);
        run("Map choices: two exposed contacts are selectable but no legal attack is promised",()=>{
            var (v,q,r)=Grid();var detail=Feedback(v,q,r);
            Assert(detail.Contains("targetDistrictId=\"43\"") && detail.Contains("targetArmyId=\"42\"") &&
                detail.Contains("(2,1)") && !detail.Contains("cityId") && !detail.Contains("allowed"),"Targets missing");
            Assert(!r.Succeeded && !r.IsValid && q.TargetTileIndex==12 && q.TargetDistrictGuid==0 &&
                q.TargetArmyGuid==0,"Rewrote failed request");
            r.ResultFrame=null;
            Assert(Feedback(v,q,r).Contains("Refresh map_hex"),"Expected read-only fallback");
        });
        void Refuse(string label,Action<EmpireCompleteHumanView,BattlePreviewRequestDto,BattlePreviewDto> change)
        {
            run("Map choices: refuse "+label,()=>{
                var (v,q,r)=Grid();change(v,q,r);
                var hint=Feedback(v,q,r);
                Assert(!hint.Contains("42") && !hint.Contains("43") && !hint.Contains("targetArmyId") &&
                    !hint.Contains("targetDistrictId"),"Leaked an unbound target.");
            });
        }
        Refuse("fogged", (v,_,_)=>v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged");
        Refuse("unknown", (v,_,_)=>v.Map.ExploredHexTiles[1].VisibilityState="");
        Refuse("map missing", (v,_,_)=>v.Map.HexTilesIncluded=false);
        Refuse("repeated cell", (v,_,_)=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[1]));
        Refuse("repeated district", (v,_,_)=>v.Map.ExploredHexTiles[0].VisibleDistrictGuid=43);
        Refuse("repeated territory", (v,_,_)=>v.Map.ExploredTerritories.Add(v.Map.ExploredTerritories[0]));
        Refuse("unowned", (v,_,_)=>v.Map.ExploredTerritories[0].OwnerEmpireIndex=-1);
        Refuse("controlled", (v,_,_)=>v.Map.ExploredTerritories[0].OwnerEmpireIndex=0);
        Refuse("unknown definition", (v,_,_)=>v.Map.ExploredHexTiles[1].DistrictName="Unknown");
        Refuse("conflicting known inventory",(v,_,_)=>v.Settlements.Add(new(){Districts=[new(){DistrictGuid=43,TileIndex=8}]}));
        Refuse("occupant absent", (v,_,_)=>v.Map.ExploredHexTiles[1].VisibleArmyGuid=0);
        Refuse("other tile", (v,_,_)=>v.Military.VisibleForeignArmies[0].TileIndex=13);
        Refuse("wrong occupant", (v,_,_)=>v.Military.VisibleForeignArmies[0].ArmyGuid=44);
        Refuse("wrong coordinate", (v,_,_)=>v.Map.ExploredHexTiles[1].Column=4);
        Refuse("unobserved actor", (v,_,_)=>v.Map.ExploredHexTiles[0].VisibleArmyGuid=0);
        Refuse("foreign actor", (_,q,_)=>q.ArmyGuid=42);
        Refuse("cross viewer", (_,_,r)=>r.ViewerEmpireIndex=1);
        Refuse("earlier frame", (_,_,r)=>r.ResultFrame=9);
        Refuse("later view", (v,_,_)=>v.Meta.SandboxFrame++);
        Refuse("wrong load", (_,q,_)=>q.ExpectedLoadId="past");
        Refuse("wrong turn", (_,q,_)=>q.ExpectedTurn=3);
        Refuse("other reason", (_,_,r)=>r.UnavailableReason="NotVisible");
        Refuse("already valid", (_,_,r)=>r.IsValid=true);
        Refuse("two requested options", (_,q,_)=>q.TargetDistrictGuid=43);
        Refuse("stale version", (v,_,_)=>v.Meta.BridgeVersion="0.6.19");
        Refuse("slot collision", (v,_,_)=>v.Map.ExploredHexTiles[1].VisibleDistrictGuid=42);
        Refuse("missing district", (v,_,_)=>v.Map.ExploredHexTiles[1].VisibleDistrictGuid=null);
    }
}
