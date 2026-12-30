using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static string CatalogObservation(EmpireCompleteHumanView v,SettlementCompleteState city,
        AvailableConstructionDto row,string currency)
    {
        string quote=CatalogFunding.Read(v,row,currency);
        return quote.Length>0 && currency=="Population"
            ? quote+" PopulationStock="+PurchaseNumber(CityReadings.Population(city)) : quote;
    }

    // A rejected ticket can leave the simulation on the input frame. Never call that a
    // refreshed price. Require the actual typed recheck and the same visible provider,
    // card, seat, settlement, site and readings on the two sides of the ticket.
    private static string? SameFramePurchase(GameActionCommandDto cmd,GameActionResultDto result,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong id,string currency)
    {
        var m=before.Meta;
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
            string.IsNullOrWhiteSpace(cmd.ActionId) || string.IsNullOrWhiteSpace(m.GameId) ||
            string.IsNullOrWhiteSpace(m.LoadId) || m.Turn<0 || m.SandboxFrame<0 ||
            !PlayerViewBoundary.SameFrameScope(before,after) || m.BridgeVersion!=after.Meta.BridgeVersion ||
            m.SandboxFrame!=after.Meta.SandboxFrame || before.UnavailableSections?.Count!=0 ||
            after.UnavailableSections?.Count!=0 || result.PostOrderResponse!="Invalid" ||
            result.OrderResponse!="Invalid" || result.ValidationStatus!="Rechecked" ||
            result.ValidationFrame!=m.SandboxFrame || result.ValidationReadings is not {Count:2} readings ||
            readings.Where(r=>r?.Source=="DepartmentOfIndustry.Validate"+result.OrderType).ToArray()
                is not [{Accepted:bool accepted}] ||
            readings.Where(r=>r?.Source=="AvailableConstruction.FailureFlags").ToArray()
                is not [{Accepted:null,ProviderEmpireIndex:int provider,
                    Masks:[{EnumType:"ConstructionFailureFlags",MaskHex:string mask}]}] ||
            (provider!= -1 && provider!=m.EmpireIndex) || mask.Length is <3 or >18 ||
            !mask.StartsWith("0x",StringComparison.OrdinalIgnoreCase) ||
            !ulong.TryParse(mask.AsSpan(2),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out _))
            return null;
        var a=cmd.Parameters;
        if (!a.TryGetValue("constructibleName",out var name) || string.IsNullOrWhiteSpace(name))return null;
        bool deposit=a.ContainsKey("review");
        bool located=a.TryGetValue("tileIndex",out var raw);
        int tile=-1;
        if (deposit && !located || located && (!int.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out tile) ||
            !before.Map.HexTilesIncluded || !after.Map.HexTilesIncluded ||
            !PurchaseSite(before,id,tile) || !PurchaseSite(after,id,tile) ||
            tile/m.WorldWidth>=m.WorldHeight))return null;
        (string Status,string Category,string Price,string Deposit,int? Territory)? Observe(EmpireCompleteHumanView v)
        {
            if(v.Settlements?.Where(c=>c?.SettlementGuid==id).Take(2).ToArray() is not [var city] ||
                string.IsNullOrWhiteSpace(city.Status) ||
                city.AvailableConstructions?.Where(r=>r?.DefinitionName==name).Take(2).ToArray() is not [var item] ||
                item.IsPositionable!=located || item.ProviderEmpireIndex!=provider ||
                string.IsNullOrWhiteSpace(item.Category) || item.BuyoutInputs?.SettlementStatus!=city.Status)return null;
            int? territory=located?v.Map.ExploredHexTiles.Single(t=>t.TileIndex==tile).TerritoryIndex:null;
            var quote=CatalogObservation(v,city,item,currency);
            if (quote.Length==0)return null;
            string site="";
            if(deposit)
            {
                if (OutpostPurchase.Match(v,a,out var own) is not {} option || own!=id ||
                    option.TileIndex!=tile || option.TerritoryIndex!=territory || option.AlreadyExtracted!=false ||
                    option.Column!=tile%m.WorldWidth || option.Row!=tile/m.WorldWidth ||
                    option.CatalogMatchCount!=1 || option.SimulationCatalogMatchCount!=1 ||
                    string.IsNullOrWhiteSpace(option.ResourceName))return null;
                site=" Deposit "+DepositCurrencyReadout(v,option,id,currency);
            }
            return (city.Status,item.Category,quote,site,territory);
        }
        var input=Observe(before);
        if(input is not {} card || input!=Observe(after))return null;
        string position=located?$" ({tile%m.WorldWidth},{tile/m.WorldWidth})":"";
        return $" Input F{m.SandboxFrame} cityId={id}{position}. Catalog {card.Price}. "+
            $"Recheck={accepted}. Catalog mask={mask}."+card.Deposit+
            " Same frame. No later price or specific rejection cause established.";
    }
}
