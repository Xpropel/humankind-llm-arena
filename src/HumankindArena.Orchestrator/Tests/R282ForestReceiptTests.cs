using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed record ForestCase282(EmpireCompleteHumanView A,EmpireCompleteHumanView B,
        GameActionCommandDto Cmd,GameActionResultDto Ticket)
    {
        public SettlementCompleteState Start=>A.Settlements[0];
        public SettlementCompleteState End=>B.Settlements[0];
        public AvailableConstructionDto Offer=>Start.AvailableConstructions[0];
        public AvailableConstructionDto Later=>End.AvailableConstructions[0];
        public HexTileCompleteState Old=>A.Map.ExploredHexTiles[0];
        public HexTileCompleteState Now=>B.Map.ExploredHexTiles[0];
        public OwnBuyoutCompletionDto Pay=>Ticket.ObservedBuyout!;
        public (OrderOutcomeKind Outcome,string Feedback) Read()=>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,Cmd,Ticket,A,B);
    }

    private static void RunForestReceipt282Tests(Action<string,Action> run)
    {
        const string item="Extension_Base_Reforestation",rock="TerrainType_RockyField",forest="TerrainType_Forest";
        const string line="Tile (2,21) F56 TerrainType_RockyField -> F59 TerrainType_Forest";
        const string prefix="Native completion confirmed for "+item+" in settlement 746 using Money. Native payment 438 Money, 0 Influence."+
            " Later cityId=746 F59 | Head [0] Repeatable_Science Flags=None Frozen=False.\nOwn cityId=746 F56 -> F59 | ";
        const string balance="Treasury 1000 -> 562 Money. Other changes may be included.";
        const string plain=prefix+balance,full=prefix+line+" | "+balance;
        const string args="""{"cityId":"746","available":true,"mode":"money","item":"Extension_Base_Reforestation","x":2,"y":21}""";

        EmpireCompleteHumanView Page(bool last)
        {
            var v=new EmpireCompleteHumanView();
            var m=v.Meta;
            m.GameId="forest";m.LoadId="same";m.EmpireGuid=76;m.EmpireIndex=0;m.NumberOfMajorEmpires=4;m.Turn=66;
            m.IsAlive=true;m.IsReady=false;m.BridgeVersion="0.6.20";m.WorldWidth=76;m.WorldHeight=43;m.WorldSeed=null;
            m.SandboxFrame=last?59:56;m.SeatObservationSequence=last?32:31;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
            int money=last?562:1000;
            v.Economy=new(){MoneyStockRaw=money*1000,MoneyStockExact=money,MoneyStock=money,FixedPointScale=1000,
                InfluenceStockRaw=4164297,InfluenceStockExact=4164.297m,InfluenceStock=4164.297f};
            var c=new SettlementCompleteState{SettlementGuid=746,Status="City",CityFlags="None",IsAbleToProduce=true,
                TileIndex=2501,Row=32,Column=69,MainTerritoryIndex=30,AttachedTerritoryIndices=[30,10],
                ObservedConstructionQueueLength=28,Districts=[new(){DistrictGuid=880,DefinitionName="Exploitation",
                    DistrictType="Exploitation",ConstructibleType="ExploitationDistrict",Status="None",InactiveFlags="None",
                    IsMainBorough=false,ExtractResource=null,TileIndex=1598,Column=2,Row=21}]};
            v.Settlements=[c];
            for(int i=0;i<28;i++){
                // A queued namesake on a different tile is not this direct order.
                bool other=i==27;
                c.ConstructionQueue.Add(new(){QueueIndex=i,ConstructionId=(ulong)(500+i),
                    DefinitionName=other?item:"Repeatable_Science",Category=other?"Terraformation":"Repeatable",
                    TargetTileIndex=other?1672:-1,TargetColumn=other?0:-1,TargetRow=other?22:-1,
                    FailureFlags="None",Presentation=new(){Frozen=false,FailureFlags="None"}});
            }
            var offer=new AvailableConstructionDto{DefinitionName=item,Category="Terraformation",IsAvailable=true,
                IsPositionable=true,IsArtificialWonder=false,IsSharedParticipation=false,IsEmpireWideConstruction=false,
                FailureFlags="None",FullFailureFlags="None",ProviderEmpireIndex=-1,CanAffordMoneyBuyout=true,
                BuyoutMoneyExact=438,OrderMoneyBuyoutExact=438,BuyoutWithMoneyCost=438,MoneyInstantExact=0,
                ValidPlacementTileOrder="EngineTerritoryOrder",ValidPlacementTilesTruncated=false,ValidPlacementTilesTotalCount=last?73:74};
            c.AvailableConstructions=[offer];
            var map=v.Map;map.HexTilesIncluded=true;map.TotalWorldTiles=76*43;
            map.ExploredHexTiles=[new(){TileIndex=1598,Column=2,Row=21,TerritoryIndex=10,VisibilityState="LiveVisible",
                DistrictName="",TerrainType=last?forest:rock},new(){TileIndex=2501,Column=69,Row=32,TerritoryIndex=30,
                VisibilityState="LiveVisible",DistrictName="Extension_Base_CityCenter"}];
            foreach(int region in new[]{10,30})map.ExploredTerritories.Add(new(){TerritoryIndex=region,Claimed=true,
                IsOwnedByCity=true,OwnerEmpireIndex=0,SettlementGuid=746,SettlementStatus="City",SettlementCenterTileIndex=2501});
            for(int i=0;i<73;i++){
                offer.ValidPlacementTiles.Add(new(){TileIndex=1672+i,Column=i,Row=22,TerritoryIndex=10});
                map.ExploredHexTiles.Add(new(){TileIndex=1672+i,Column=i,Row=22,TerritoryIndex=10,
                    VisibilityState="LiveVisible",DistrictName="",TerrainType=rock});
            }
            map.ExploredTileCount=map.VisibleTileCount=map.ExploredHexTiles.Count;
            if(!last)offer.ValidPlacementTiles.Add(new(){TileIndex=1598,Column=2,Row=21,TerritoryIndex=10});
            return v;
        }

        Dictionary<string,string> Selector()=>new(){["cityId"]="746",["available"]="true",["mode"]="money",
            ["item"]=item,["x"]="2",["y"]="21"};
        ForestCase282 Case()
        {
            var a=Page(false);
            var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("plant","city_buyout",Selector(),a).Cmd
                ?? throw new InvalidOperationException("missing direct command");
            Assert(cmd.ActionType=="buyout_available_construction" && cmd.Parameters.Count==4 &&
                cmd.Parameters["tileIndex"]=="1598" && cmd.Parameters["constructibleName"]==item &&
                cmd.Parameters["currency"]=="Money" && cmd.Parameters["settlementGuid"]=="746","direct selector");
            var t=NativeBuyoutTicket17(a,cmd,1232,item,1598,"OrderBuyoutAvailableConstruction");
            t.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;
            t.PostOrderResponseValue=1;t.ObservedBuyout!.MoneyPaidExact=438;t.ObservedBuyout!.InfluencePaidExact=0;
            return new(a,Page(true),cmd,t);
        }
        void Absent(string group,params Action<ForestCase282>[] cases)
        {
            int i=0;
            foreach(var change in cases){
                var x=Case();change(x);
                var actual=x.Read();
                Assert(!actual.Feedback.Contains("Tile (2,21)",StringComparison.Ordinal) &&
                    !actual.Feedback.Contains("TerrainType_",StringComparison.Ordinal),group+" "+(++i));
            }
        }

        run("Forest282 direct payment preserves the old reply and adds exactly one paired observation",()=>{
            foreach(string source in new[]{rock,"TerrainType_DryGrass","TerrainType_Prairie","TerrainType_StoneField"}){
                var x=Case();x.Old.TerrainType=source;
                var r=x.Read();
                Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback==full.Replace(rock,source,StringComparison.Ordinal) &&
                    r.Feedback.Length-plain.Length<=96,
                    "direct receipt "+source);
                x.Now.VisibilityState="ExploredFogged";
                var original=x.Read();
                Assert(original.Outcome==r.Outcome && original.Feedback==plain,"old receipt "+source);
            }
            var a=Page(false);
            foreach(var edit in new Action<Dictionary<string,string>>[]{
                d=>d["index"]="0",d=>d.Remove("y"),d=>d["item"]="Forest",d=>d["cityId"]="745",
                d=>d["item"]=item.ToLowerInvariant(),d=>d["x"]="76"}){
                var p=Selector();edit(p);
                Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("plant","city_buyout",p,a).Cmd==null,
                    "ambiguous direct selector");
            }
        });

        run("Forest282 signed text includes the pair before notices but no queue-order framing",()=>{
            var x=Case();var r=x.Read();
            Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback==full && r.Feedback.Length-plain.Length==67,
                "missing native success");
            x.Ticket.OutcomeKind=r.Outcome;x.Ticket.VerificationMessage=r.Feedback;
            var call=new LlmToolCall{Id=x.Cmd.ActionId,Name="city_buyout",ArgumentsJson=args};
            var raw=new ToolProcessOutcome(true,"SUCCESS: "+r.Feedback,[(x.Cmd,x.Ticket)],x.B);
            foreach(var result in new[]{raw,raw.AppendTurnAlert("- **Updated this turn** Money=562")}){
                string text=result.Feedback;
                var proof=ToolDeliveryProof.Capture(text,0,66,x.A,x.B,call.Name,args,action:call.Id)!
                    .WithFramedOrder(call,result,x.A,0,66,text);
                Assert(proof is {Schema:1,InputFrame:56,ReturnedFrame:59,InputObservation:31,ReturnedObservation:32,OrderText:null} &&
                    proof.InputCapturedAtUtc==x.A.Meta.CapturedAtUtc && proof.ReturnedCapturedAtUtc==x.B.Meta.CapturedAtUtc &&
                    proof.BodyChars==text.Length && proof.BodySha256==Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))) &&
                    proof.HasFullBody(text+"\n\nlater notice") && !proof.HasFullBody(text[..^1]) &&
                    !proof.HasFullBody(text.Replace(line+" | ","",StringComparison.Ordinal)) &&
                    !proof.HasFullBody(text.Replace("F59 Terrain","F60 Terrain",StringComparison.Ordinal)) &&
                    !proof.HasFullBody(text.Replace("438 Money","439 Money",StringComparison.Ordinal)),"signed body or clocks");
            }
        });

        run("Forest282 no completion from another ticket, selector, payment channel or frame",()=>{
            int i=0;
            foreach(var change in new Action<ForestCase282>[]{
                x=>x.Ticket.IsTimeout=true,x=>x.Ticket.PostOrderResponse="Invalid",x=>x.Ticket.ActionId="other",
                x=>x.Ticket.ObservedBuyout=null!,x=>x.Pay.Completed=false,x=>x.Pay.HasBeenBoughtOut=false,
                x=>x.Pay.FailureFlags="Blocked",x=>x.Pay.InfluencePaidExact=null,x=>x.Pay.MoneyPaidExact=null,
                x=>x.Pay.OrderCurrencyType="Influence",x=>x.Pay.ConstructionId=500,x=>x.Pay.TileIndex=1672,
                x=>x.Pay.ActionId="another",x=>x.Pay.SettlementGuid=747,x=>x.Pay.ViewerEmpireIndex=1,x=>x.Pay.Turn++,
                x=>x.Pay.GameId="new",x=>x.Pay.LoadId="other",x=>x.Ticket.OrderType="OrderBuyoutConstructionAt",
                x=>x.Cmd.Parameters["tileIndex"]="1672",x=>x.Cmd.Parameters["constructibleName"]="Extension_Other",
                x=>x.Cmd.Parameters["currency"]="Population",x=>x.B.Meta.SandboxFrame=56,x=>x.B.Meta.EmpireIndex=2,
                x=>x.B.Meta.EmpireGuid++,x=>x.B.Meta.GameId="other",x=>x.B.Meta.LoadId="reload",x=>x.B.Meta.Turn++,
                x=>x.B.UnavailableSections.Add("Map"),x=>x.Start.AvailableConstructions.Add(x.Offer)}){
                var x=Case();change(x);var r=x.Read();
                Assert(r.Outcome!=OrderOutcomeKind.Applied && !r.Feedback.Contains("TerrainType_",StringComparison.Ordinal),
                    "unbound completion "+(++i));
            }
        });

        run("Forest282 old payment survives an unproved terrain observation",()=>{
            int i=0;
            foreach(var change in new Action<ForestCase282>[]{
                x=>x.Old.VisibilityState="ExploredFogged",x=>x.Now.VisibilityState="Detected",
                x=>x.Now.TerrainType="TerrainType_WoodLand",x=>x.Old.TerrainType=forest,
                x=>x.B.Meta.SeatObservationSequence=31,x=>x.B.Meta.CapturedAtUtc=x.A.Meta.CapturedAtUtc,
                x=>x.End.Districts[0].DistrictGuid++,x=>x.B.Map.ExploredTerritories[0].OwnerEmpireIndex=1,
                x=>x.Later.ValidPlacementTilesTruncated=true,x=>x.Offer.BuyoutMoneyExact=439,
                x=>x.End.ConstructionQueue[^1].ConstructionId=899,x=>x.B.Economy.InfluenceStockRaw++}){
                var x=Case();change(x);var r=x.Read();
                Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback==plain,"unchanged payment "+(++i));
            }
        });

        run("Forest282 attachment, catalog, roster, queue and balance proofs cannot be borrowed",()=>{
            Absent("source",x=>x.Now.TerrainType="TerrainType_Forest\nextra",x=>x.Old.TerrainType="TerrainType_Unknown",
                x=>x.Now.IsWater=true,x=>x.Old.DistrictName="Extension_Other",x=>x.Now.VisibleDistrictGuid=880,
                x=>x.B.Map.HexTilesIncluded=false,x=>x.Now.Column++,x=>x.B.Map.ExploredHexTiles.Add(x.Now),
                x=>x.Now.TerritoryIndex=30,x=>x.B.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged",
                x=>x.End.AttachedTerritoryIndices.Remove(10),x=>x.B.Map.ExploredTerritories[0].SettlementGuid=747,
                x=>x.B.Map.ExploredTerritories[0].IsOwnedByCity=false,x=>x.A.Map.ExploredTerritories[0].SettlementCenterTileIndex++,
                x=>x.End.Districts.Clear(),x=>x.End.Districts.Add(x.End.Districts[0]),x=>x.Start.Districts[0].ExtractResource=true,
                x=>x.End.Districts[0].InactiveFlags="Blocked",x=>x.Start.Districts[0].DefinitionName="Extension_Other",
                x=>x.B.Map.ExploredHexTiles[^1].VisibleDistrictGuid=880,
                x=>x.B.Settlements.Add(new(){SettlementGuid=747,TileIndex=5,Districts=[x.End.Districts[0]]}));
            Absent("menu",x=>x.Offer.IsPositionable=false,x=>x.Offer.IsAvailable=false,x=>x.Later.Category="ExtensionDistrict",
                x=>x.End.AvailableConstructions.Clear(),x=>x.End.AvailableConstructions.Add(x.Later),
                x=>x.Offer.ValidPlacementTiles[^1].TerritoryIndex++,x=>x.Offer.ValidPlacementTiles[^1].Column++,
                x=>x.Offer.ValidPlacementTiles[^1].Showable=false,x=>x.Offer.ValidPlacementTiles[^1].OverbuiltDistrictDefinitionName="X",
                x=>x.Offer.ValidPlacementTiles[^1]=x.Offer.ValidPlacementTiles[0],
                x=>x.Offer.ValidPlacementTiles[0]=x.Offer.ValidPlacementTiles[^1],
                x=>x.Later.ValidPlacementTiles[0]=x.Offer.ValidPlacementTiles[^1],x=>x.Later.ValidPlacementTilesTotalCount=null,
                x=>x.Offer.ValidPlacementTileOrder="",x=>x.Offer.OrderMoneyBuyoutExact=437,x=>x.Offer.CanAffordMoneyBuyout=false,
                x=>x.Offer.CanBeBoughtOutWithMoney=false,x=>x.Offer.FullFailureFlags="Blocked",x=>x.Offer.IsSharedParticipation=true);
            Absent("queue",x=>x.End.ObservedConstructionQueueLength=null,x=>x.End.ConstructionQueue[^1].QueueIndex=0,
                x=>x.Start.ConstructionQueue[^1].TargetRow++,x=>x.End.ConstructionQueue[26].DefinitionName=item,
                x=>x.End.ConstructionQueue[26].Category="Unit",x=>{foreach(var c in new[]{x.Start,x.End}){
                    var q=c.ConstructionQueue[^1];q.TargetColumn=2;q.TargetRow=21;q.TargetTileIndex=1598;}},
                x=>{foreach(var c in new[]{x.Start,x.End})c.ConstructionQueue[26].ConstructionId=500;});
            foreach(ulong id in new ulong[]{1232,801}){
                var c=new SettlementCompleteState{SettlementGuid=747,Status="City",TileIndex=5,Column=5,
                    ObservedConstructionQueueLength=1,ConstructionQueue=[new(){QueueIndex=0,ConstructionId=id,
                        Category="Terraformation",DefinitionName=item,TargetTileIndex=id==1232?1673:1598,
                        TargetRow=id==1232?22:21,TargetColumn=id==1232?1:2}]};
                Absent("another city "+id,x=>x.B.Settlements.Add(c));
            }
            Absent("money",x=>x.Pay.MoneyPaidExact=437,x=>x.Pay.InfluencePaidExact=1,x=>x.Pay.CompletionMoneyPaidExact=1,
                x=>x.Ticket.PostOrderResponseValue=2,x=>x.Ticket.EngineFailureFlags=["Blocked"],x=>x.Ticket.FailureCode="Failed",
                x=>x.Ticket.ValidationReadings=[new(){Source="Other",Accepted=false}],
                x=>x.B.Economy.MoneyStockRaw=null,x=>x.B.Economy.MoneyStock=563,x=>x.A.Economy.FixedPointScale=1,
                x=>x.Cmd.Parameters["extra"]="1",x=>x.Cmd.Parameters["tileIndex"]="01598",
                x=>{var e=x.B.Economy;e.MoneyStock=563;e.MoneyStockRaw=563000;e.MoneyStockExact=563;});
        });
    }
}
