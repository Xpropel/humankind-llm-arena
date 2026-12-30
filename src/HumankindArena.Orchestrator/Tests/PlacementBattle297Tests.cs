using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using QueueTool = HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPlacementBattle297Tests(Action<string,Action> run)
    {
        const string clue = "Before submission at F42, (0,0) was in a visible battle area. The cause of rejection is unknown. " +
            "Check other sites with map_city(cityId=\"71\",previewItem=\"Extension_Base_Food\",compact=true).";

        static (EmpireCompleteHumanView View, QueueTool.QueuePlan Plan, GameActionResultDto Ticket)
            Sample(string x="0",string operation="add")
        {
            var v=new EmpireCompleteHumanView
            {
                Meta=new()
                {
                    BridgeVersion="0.6.20", GameId="sample", LoadId="local", IsAlive=true, Turn=7,
                    EmpireIndex=1, EmpireGuid=8, NumberOfMajorEmpires=3, WorldWidth=10, WorldHeight=5,
                    SandboxFrame=42, SeatObservationSequence=19, CapturedAtUtc=DateTimeOffset.UnixEpoch
                },
                Settlements=[new()
                {
                    SettlementGuid=71, Status="City", CityFlags="None", IsAbleToProduce=true,
                    MainTerritoryIndex=4, AttachedTerritoryIndices=[5], TileIndex=14, Column=4, Row=1,
                    ObservedConstructionQueueLength=0,
                    AvailableConstructions=[new()
                    {
                        DefinitionName="Extension_Base_Food", Category="ExtensionDistrict", ProviderEmpireIndex=-1,
                        IsAvailable=true, IsPositionable=true, IsEmpireWideConstruction=false, IsArtificialWonder=false,
                        IsSharedParticipation=false, FailureFlags="None", FullFailureFlags="None",
                        ValidPlacementTilesTotalCount=2, ValidPlacementTilesTruncated=false,
                        ValidPlacementTiles=[new(){TileIndex=0,Column=0,Row=0,TerritoryIndex=5},
                                             new(){TileIndex=1,Column=1,Row=0,TerritoryIndex=5}]
                    }]
                }],
                Map=new()
                {
                    HexTilesIncluded=true, TotalWorldTiles=50, ExploredTileCount=3, VisibleTileCount=3,
                    ExploredTerritories=[new(){TerritoryIndex=4,OwnerEmpireIndex=1,SettlementGuid=71},
                                         new(){TerritoryIndex=5,OwnerEmpireIndex=1,SettlementGuid=71}],
                    ExploredHexTiles=[new(){TileIndex=0,Column=0,Row=0,TerritoryIndex=5,VisibilityState="LiveVisible"},
                                      new(){TileIndex=1,Column=1,Row=0,TerritoryIndex=5,VisibilityState="LiveVisible"},
                                      new(){TileIndex=14,Column=4,Row=1,TerritoryIndex=4,VisibilityState="LiveVisible"}]
                }
            };
            v.Military.ActiveBattles.Add(new()
            {
                BattleGuid=872, ViewerBattleSlot=0, AttackerEmpireIndex=8, DefenderEmpireIndex=1, ArenaSize=6,
                BattleState="WaitingSandboxTurnBegin", BattleType="Normal", ViewerTurn=new()
                {
                    EmpireIndex=1, ViewerRole="Defender", OwnGroupRole="Defender", OwnContenderVerified=true,
                    BattleState="WaitingSandboxTurnBegin", VisibleArenaTiles=[0,14], BattleSightOnly=[]
                }
            });
            var plan=QueueTool.MakeQueuePlan(v,"sample-order",new()
            {
                ["op"]=operation,["cityId"]="71",["item"]="Extension_Base_Food",["x"]=x,["y"]="0"
            },false);
            var cmd=plan.Orders.Single();
            var result=new GameActionResultDto
            {
                ActionId=cmd.ActionId, ActionType=cmd.ActionType, Succeeded=false, OutcomeKind=OrderOutcomeKind.Failed,
                OrderType="OrderEnqueueConstructible", OrderResponse="Invalid", PostOrderResponse="Invalid",
                PostOrderResponseValue=2, ValidationStatus="Rechecked", ValidationFrame=42, EngineFailureFlags=[],
                Message=$"Invalid [ConstructibleIsValid=false(tile={x}, def=Extension_Base_Food, tileArmy=none, tileDistrict=none)]",
                ValidationReadings=[
                    new(){Source="DepartmentOfIndustry.ValidateOrderEnqueueConstructible",Accepted=false},
                    new(){Source="AvailableConstruction.FailureFlags",ProviderEmpireIndex=-1,
                        Masks=[new(){EnumType="ConstructionFailureFlags",MaskHex="0x0",Names=[]}]}]
            };
            return (v,plan,result);
        }

        static string? Read(EmpireCompleteHumanView view, QueueTool.QueuePlan plan, GameActionResultDto ticket) =>
            SimulationOrderToolHandler.PlacementBattleNotice(view,plan,plan.Orders[0],ticket);

        run("R297 a rejected district keeps the original verdict and adds only its input arena overlap",()=>
        {
            foreach (var operation in new[]{"add","top"})
            foreach (var x in new[]{"0","1"})
            {
                var (view,plan,ticket)=Sample(x,operation);
                string original=ticket.Message;
                int posts=0,refreshes=0;
                var result=QueueTool.ExecuteSteps(view,plan,(_,_)=>Task.CompletedTask,
                    cmd=>{posts++;return Task.FromResult(ticket);},
                    previous=>{refreshes++;return Task.FromResult<EmpireCompleteHumanView?>(previous);},
                    CancellationToken.None).GetAwaiter().GetResult();
                var audit=result.AuditedActions.Single();
                Assert(!result.Succeeded && result.ErrorCode=="Invalid" && result.TargetKey=="71" &&
                    ReferenceEquals(result.UpdatedView,view) && posts==1 && refreshes==0 &&
                    ReferenceEquals(audit.Cmd,plan.Orders.Single()) && ReferenceEquals(audit.Res,ticket) &&
                    ticket.Message==original && ticket.PostOrderResponseValue==2 && ticket.OutcomeKind==OrderOutcomeKind.Failed &&
                    ticket.VerificationMessage=="Rejected. No further orders sent." &&
                    result.Feedback.Contains(original) && result.Feedback.Contains(ticket.VerificationMessage),
                    "The diagnostic changed submission, the ticket or rejection.");
                Assert(result.Feedback.Split('\n').Count(line=>line==clue)==(x=="0"?1:0) &&
                    result.Feedback.Contains("visible battle area")== (x=="0") &&
                    !result.Feedback.Contains("battleId=") && !result.Feedback.Contains("ConstructionInsideBattle"),
                    "A city center or another candidate substituted for the requested site.");
            }
        });

        run("R297 site overlap requires the same native invalid ticket and matching readback",()=>
        {
            var (view,plan,ticket)=Sample();
            Assert(Read(view,plan,ticket)==clue,"Missing confirmed site clue.");
            Action<GameActionResultDto>[] changes=[
                t=>t.ActionId="other",t=>t.ActionType="buyout_construction",t=>t.OrderType="PreFlightValidation",
                t=>t.Succeeded=true,t=>t.IsTimeout=true,t=>t.OutcomeKind=OrderOutcomeKind.PendingOrUnverified,
                t=>t.OrderResponse="SelectionUnconfirmed",t=>t.PostOrderResponse=null,t=>t.PostOrderResponseValue=null,
                t=>t.PostOrderResponseValue=1,t=>t.SubmittedTargetTile=1,t=>t.ValidationFrame=43,t=>t.ValidationFrame=null,
                t=>t.ValidationStatus=null,t=>t.ValidationReadings.Clear(),t=>t.ValidationReadings[0].Accepted=true,
                t=>t.ValidationReadings[1].ProviderEmpireIndex=1,t=>t.ValidationReadings[1].Masks[0].MaskHex="0x1",
                t=>t.ValidationReadings[1].Masks[0].Names=["Locked"],t=>t.EngineFailureFlags=["InvalidPlacement"],
                t=>t.FailureCode="InsufficientMoney",t=>t.Message="",t=>t.Message+=t.Message,
                t=>t.Message=t.Message.Replace("tile=0","tile=1"),t=>t.Message=t.Message.Replace("_Food","_Industry")];
            foreach (var change in changes)
            {
                var sample=Sample();
                change(sample.Ticket);
                Assert(Read(sample.View,sample.Plan,sample.Ticket)==null,"Unbound ticket or competing explanation.");
            }
            Assert(Read(view,plan with {City=72},ticket)==null &&
                Read(view,plan with {Operation="top"},ticket)==null &&
                Read(view,plan with {Research=true},ticket)==null &&
                Read(view,plan with {Orders=[plan.Orders[0],plan.Orders[0]]},ticket)==null &&
                SimulationOrderToolHandler.PlacementBattleNotice(view,plan,Sample().Plan.Orders[0],ticket)==null,
                "Wrong plan, slot or action instance.");
            foreach(var key in new[]{"settlementGuid","tileIndex","constructibleName","atTop"})
            {
                var sample=Sample();
                sample.Plan.Orders[0].Parameters[key]=key=="tileIndex"?"1":"wrong";
                Assert(Read(sample.View,sample.Plan,sample.Ticket)==null,"Mismatched placement argument.");
            }
        });

        run("R297 placement clues stay inside one current city, seat and visible battle cell",()=>
        {
            Action<EmpireCompleteHumanView>[] changes=[
                v=>v.Meta.EmpireIndex=0,v=>v.Meta.WorldSeed=1,v=>v.Meta.LoadId="",v=>v.Meta.SeatObservationSequence=null,
                v=>v.Meta.BridgeVersion="0.6.19",v=>v.Meta.IsAlive=false,v=>v.UnavailableSections.Add("Military"),
                v=>v.Map.HexTilesIncluded=false,v=>v.Map.ExploredHexTiles[0].VisibilityState="Detected",
                v=>v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged",v=>v.Map.ExploredHexTiles[0].Column=1,
                v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[0]),v=>v.Map.ExploredTerritories[1].SettlementGuid=72,
                v=>v.Map.ExploredTerritories[1].OwnerEmpireIndex=2,v=>v.Settlements[0].AttachedTerritoryIndices.Clear(),
                v=>v.Settlements.Add(v.Settlements[0]),v=>v.Settlements[0].AvailableConstructions.Clear(),
                v=>v.Settlements[0].AvailableConstructions[0].ValidPlacementTiles[0].TerritoryIndex=4,
                v=>v.Settlements[0].AvailableConstructions[0].ValidPlacementTiles.RemoveAt(0),
                v=>v.Settlements[0].AvailableConstructions[0].IsSharedParticipation=true,
                v=>v.Settlements[0].AvailableConstructions[0].FullFailureFlags="ConstructionInsideBattle",
                v=>v.Military.ActiveBattles.Clear(),v=>v.Military.ActiveBattles[0].IsFinished=true,
                v=>v.Military.ActiveBattles[0].BattleGuid=0,v=>v.Military.ActiveBattles[0].NativeBattleIndex=0,
                v=>v.Military.ActiveBattles[0].ViewerBattleSlot=1,v=>v.Military.ActiveBattles[0].DefenderEmpireIndex=0,
                v=>v.Military.ActiveBattles[0].ViewerTurn.EmpireIndex=0,
                v=>v.Military.ActiveBattles[0].ViewerTurn.OwnContenderVerified=null,
                v=>v.Military.ActiveBattles[0].ViewerTurn.ViewerRole="AllyReinforcementCandidate",
                v=>v.Military.ActiveBattles[0].ViewerTurn.BattleState="Deployment",
                v=>v.Military.ActiveBattles[0].ViewerTurn.VisibleArenaTiles=[14],
                v=>v.Military.ActiveBattles[0].ViewerTurn.VisibleArenaTiles=[0,0],
                v=>v.Military.ActiveBattles[0].ViewerTurn.BattleSightOnly=[0],
                v=>v.Military.ActiveBattles.Add(v.Military.ActiveBattles[0])];
            foreach (var change in changes)
            {
                var (view,plan,ticket)=Sample();
                change(view);
                Assert(Read(view,plan,ticket)==null,"Unverified placement, ownership or battle visibility.");
            }
        });
    }
}
