using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCampRejectionChecks(Action<string,Action> run)
    {
        EmpireCompleteHumanView Snapshot(bool after)
        {
            var v=FieldView(3);var m=v.Meta;m.BridgeVersion=ArenaRelease.Current;
            m.GameId="game";m.LoadId="load";m.EmpireIndex=3;m.NumberOfMajorEmpires=4;m.IsAlive=true;m.Turn=7;
            m.SandboxFrame=after?1153:1152;m.SeatObservationSequence=after?355:354;m.WorldWidth=76;m.WorldHeight=48;
            v.UnavailableSections.Clear();
            var actor=FieldIdentity.Army(v,33)!;actor.ArmyGuid=696;actor.Column=49;actor.Row=15;actor.TileIndex=1189;
            actor.TerritoryIndex=45;actor.OwnerEmpireIndex=3;
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=1189,Column=49,Row=15,TerritoryIndex=45,VisibilityState="LiveVisible"},
                new(){TileIndex=1037,Column=49,Row=13,TerritoryIndex=43,VisibilityState="LiveVisible"}];
            v.Economy.FixedPointScale=1000;v.Economy.InfluenceStockExact=16;v.Economy.InfluenceStockRaw=16000;
            v.Economy.InfluenceStock=16;v.Economy.MoneyStockExact=10;v.Economy.MoneyStock=10;v.Economy.MoneyStockRaw=10000;
            return v;
        }
        GameActionCommandDto Command()=>new(){ActionId="a",ActionType="goto_and_settle",
            Parameters=new(){["armyGuid"]="696",["maxTurns"]="1",["tileIndex"]="1037",["convertIntoCity"]="false"}};
        GameActionResultDto Ticket(string reason="NotEnoughInfluence")=>new(){ActionId="a",ActionType="goto_and_settle",
            OrderType="OrderGoToAndSettle",OrderResponse="Invalid",PostOrderResponse="Invalid",PostOrderResponseValue=2,
            PathResultStatus="Success",ValidationStatus="Rechecked",ValidationFrame=1153,EngineFailureFlags=[reason],
            ValidationReadings=[new(){Source="ArmyActionHelper.FillCreateCampFailures",
                Masks=[new(){EnumType="ArmyActionFailureFlags_Part1",
                    MaskHex=reason=="TrespassingStatus"?"0x2000000000000":"0x8000000000000",Names=[reason]},
                    new(){EnumType="ArmyActionFailureFlags_Part2",MaskHex="0x0",Names=[]}],
                CampPrice=reason=="TrespassingStatus"?null:new(){GameId="game",LoadId="load",Viewer=3,Turn=7,Frame=1153,Tile=1037,ArmyGuid=696,
                    InstantInfluenceCostExact=reason=="NotEnoughInfluence"?19:null,
                    InstantMoneyCostExact=reason=="NotEnoughMoney"?10.125m:null}}]};
        string Detail(GameActionResultDto ticket,EmpireCompleteHumanView? view=null)=>
            SimulationOrderToolHandler.CampRejectionDetail(Command(),ticket,Snapshot(false),view??Snapshot(true),false);
        run("SR37 camp rejection compares the native price to the correct stock at the recheck",()=>
        {
            var old=Snapshot(false);var current=Snapshot(true);
            string outcome=Detail(Ticket(),current);
            Assert(outcome.Contains("F1153 site (49,13) required 19 Influence, balance 16, shortfall 3 (unchanged since F1152)") &&
                !outcome.Contains("Money"),"Mixed wallets or target.");
            Assert(Detail(Ticket("NotEnoughMoney")).Contains("10.125 Money, balance 10, shortfall 0.125"),"Lost precision.");
            current.Economy.InfluenceStockRaw=17000;current.Economy.InfluenceStockExact=17;current.Economy.InfluenceStock=17;
            Assert(Detail(Ticket(),current).Contains("shortfall 2 (observed 16 -> 17 since F1152)"),"New balance not shown.");
            Assert(SimulationOrderToolHandler.CampRejectionDetail(Command(),Ticket(),old,current,true)=="" &&
                SimulationOrderToolHandler.CampRejectionDetail(Command(),Ticket(),old,null,false)=="","Invented a wallet refresh.");
            string crossing=Detail(Ticket("TrespassingStatus"));
            Assert(crossing.Contains("army 696 remained at (49,15) in territory 45") &&
                crossing.Contains("site (49,13) is in territory 43") && !crossing.Contains("shortfall"),"Origin and destination combined.");
        });
        run("SR37 camp rejection withholds stale quotes, inconsistent quantities and information behind fog",()=>
        {
            foreach(var corrupt in new Action<GameActionResultDto>[] {
                t=>t.ActionId="another",t=>t.Succeeded=true,t=>t.IsTimeout=true,t=>t.OrderType="OrderArmyConvertToCity",
                t=>t.EngineFailureFlags=["Other"],t=>t.ValidationReadings[0].Masks[0].Names=["Other"],
                t=>t.ValidationReadings[0].CampPrice.Tile=1189,t=>t.ValidationReadings[0].CampPrice.Viewer=0,
                t=>t.ValidationReadings[0].CampPrice.LoadId="copy",t=>t.ValidationReadings[0].CampPrice.Frame=1152,
                t=>t.ValidationReadings[0].CampPrice.InstantInfluenceCostExact=15,
                t=>t.ValidationReadings[0].CampPrice.InstantMoneyCostExact=0,t=>t.ValidationFrame=1154})
            {var t=Ticket();corrupt(t);Assert(Detail(t)=="","Unbound camp cost.");}
            foreach(var corrupt in new Action<EmpireCompleteHumanView>[] {
                v=>v.Meta.EmpireIndex=2,v=>v.Meta.GameId="new",v=>v.Meta.Turn=8,v=>v.Meta.SandboxFrame=1154,
                v=>v.Meta.SeatObservationSequence=354,v=>v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged",
                v=>v.Map.ExploredHexTiles[1].TerritoryIndex=44,v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[1]),
                v=>v.Economy.InfluenceStock=9,v=>v.Economy.InfluenceStockExact=18,v=>v.Economy.InfluenceStockRaw=null,
                v=>v.Economy.FixedPointScale=0,v=>FieldIdentity.Army(v,696)!.TileIndex=1037})
            {var v=Snapshot(true);corrupt(v);Assert(Detail(Ticket(),v)=="","Stale stock or unseen target.");}
        });
    }
}
