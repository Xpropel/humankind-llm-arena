using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSelectedPaymentObservationTests(Action<string,Action> run)
    {
        // The observed input price was 66 in the city catalog. The site price, owner
        // controls and native slot below are deliberate test inputs, not T50 facts.
        const string item="Extension_Base_Luxury";
        static EmpireCompleteHumanView Snapshot(int frame)
        {
            var v=Batch2BaseView(0);
            v.Meta.GameId="payment";v.Meta.LoadId="test";v.Meta.EmpireIndex=0;v.Meta.WorldSeed=null;
            v.Meta.Turn=50;v.Meta.SandboxFrame=frame;v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.WorldWidth=76;v.Meta.WorldHeight=43;
            v.Economy.Resources=[new(){MapResourceName="Luxury11",HasAppeared=true}];
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=2314,Column=34,Row=30,TerritoryIndex=35,
                VisibilityState="ExploredFogged",ResourceDepositIndex=98464511,ResourceDepositName="Luxury11"}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=35,SettlementGuid=776,OwnerEmpireIndex=0,
                ExploredResourceDeposits=[new(){TileIndex=2314,Column=34,Row=30,DepositIndex=98464511,TerritoryIndex=35,
                    OwnerEmpireIndex=0,ExtractorStateKnown=true,HasExtractor=false,ResourceName="Luxury11"}]}];
            v.Settlements=[new(){SettlementGuid=776,Status="City",MainTerritoryIndex=31,AttachedTerritoryIndices=[35],
                AvailableConstructions=[new(){DefinitionName=item,Category="ExtensionDistrict",ProviderEmpireIndex=-1,
                    IsPositionable=true,IsAvailable=true,CanAffordMoneyBuyout=false,
                    BuyoutInputs=new(){SettlementStatus="City",Captured=false,DefinitionAllowsBuyout=true,
                        BuyoutWithMoney=true,MoneyOnly=false,InfluenceOnly=false},
                    UiBuyoutPrices=new(){TotalBuyoutWithMoneyCost=66,TotalBuyoutWithInfluenceCost=816244}}],
                DepositDevelopmentOptions=[new(){TileIndex=2314,Column=34,Row=30,TerritoryIndex=35,ResourceName="Luxury11",
                    DepositIndex=98464511,ExtractorDefinitionName=item,AlreadyExtracted=false,CanBuyWithMoney=false,
                    CanAffordMoney=false,MoneyTotalExact=67.25m,InfluenceTotalExact=913213m,IsPlacementValid=true,
                    CatalogMatchCount=1,SimulationCatalogMatchCount=1},new(){TileIndex=2370,ResourceName="EXCLUDED"}]},
                new(){SettlementGuid=2374,Status="Camp",Name="EXCLUDED"}];
            return v;
        }
        static GameActionCommandDto Command(EmpireCompleteHumanView v)
        {
            string review=OutpostPurchase.Review(0,50,776,v.Settlements[0].DepositDevelopmentOptions[0],"Money");
            return new(){ActionId="one",ActionType="buyout_available_construction",
                Parameters=new(){["settlementGuid"]="776",["constructibleName"]=item,["tileIndex"]="2314",
                    ["currency"]="Money",["review"]=review}};
        }
        run("Purchase50: operator receipt retains only the selected site's separate raw, denied and changed prices",()=>
        {
            var start=Snapshot(8529);var end=Snapshot(8532);
            var cmd=Command(start);
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=false,
                OrderResponse="Invalid",PostOrderResponse="Invalid"};
            var updated=end.Settlements[0].DepositDevelopmentOptions[0];
            updated.MoneyTotalExact=0;updated.CanBuyWithMoney=null;updated.CanAffordMoney=null;
            var scan=PlayerOrderObservation.Capture(0,50,start,new(false,"",[(cmd,ticket)],end))!;
            var s=scan.Input.GetProperty("Selections")[0];
            var a=s.GetProperty("SelectedPayment");
            var b=scan.Returned!.Value.GetProperty("Selections")[0].GetProperty("SelectedPayment");
            var site=a.GetProperty("Site");var menu=a.GetProperty("Menu");var deposit=a.GetProperty("Deposit");
            Assert(a.GetProperty("Frame").GetInt32()==8529 && b.GetProperty("Frame").GetInt32()==8532 &&
                a.GetProperty("Currency").GetString()=="Money" && site.GetProperty("VisibilityState").GetString()=="ExploredFogged" &&
                menu.GetProperty("ProviderEmpireIndex").GetInt32()==-1 && menu.GetProperty("UiTotal").GetDecimal()==66 &&
                menu.GetProperty("CurrencyEnabled").GetBoolean() && !menu.GetProperty("Affordable").GetBoolean() &&
                s.GetProperty("Deposit").GetProperty("Money").ValueKind==JsonValueKind.Null &&
                deposit.GetProperty("MoneyTotalExact").GetDecimal()==67.25m && !deposit.GetProperty("Check").GetBoolean() &&
                b.GetProperty("Deposit").GetProperty("Check").ValueKind==JsonValueKind.Null &&
                b.GetProperty("Deposit").GetProperty("MoneyTotalExact").GetDecimal()==0,
                "Raw amounts were collapsed into an actionable price, forecast or denial.");
            var text=a.GetRawText()+b.GetRawText();
            Assert(new[]{"EXCLUDED",cmd.Parameters["review"],"98464511","913213","816244","2374"}.All(x=>!text.Contains(x)),
                "A different currency, unrelated asset, raw identity or review entered the payment excerpt.");
        });
        run("Purchase50: foreign or unresolved payment evidence stays absent from the extra observation",()=>
        {
            var start=Snapshot(8529);var end=Snapshot(8532);var cmd=Command(start);
            bool Missing()=>JsonSerializer.SerializeToElement(CityOrderObservation.Select(end,cmd,start))
                .GetProperty("SelectedPayment").ValueKind==JsonValueKind.Null;
            end.Map.ExploredTerritories[0].SettlementGuid=2374;Assert(Missing(),"Reassigned territory.");
            end=Snapshot(8532);end.Economy.Resources[0].HasAppeared=false;Assert(Missing(),"Unrevealed resource.");
            end=Snapshot(8532);end.Map.ExploredHexTiles[0].VisibilityState="GodOmniscient";Assert(Missing(),"Omniscient tile.");
            end=Snapshot(8532);end.Meta.EmpireIndex=2;Assert(Missing(),"Foreign seat.");
            end=Snapshot(8532);end.Settlements[0].DepositDevelopmentOptions[0].DepositIndex++;Assert(Missing(),"New deposit.");
            end=Snapshot(8532);end.Settlements[0].AvailableConstructions[0].ProviderEmpireIndex=2;Assert(Missing(),"Provider mismatch.");
            end=Snapshot(8532);cmd.Parameters["review"]="changed";Assert(Missing(),"Bad binding.");
            cmd.Parameters.Remove("review");Assert(Missing(),"Review omitted for an identified deposit.");
        });
    }
}
