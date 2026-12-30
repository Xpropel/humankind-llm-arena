namespace HumankindArena.Contracts
{
    // Site order checks and the human settlement cursor test different things.
    // Never infer either one from a price or from the treasury balance.
    public sealed class DepositPurchaseChecks
    {
        public string SettlementStatus { get; set; }
        public bool? Captured { get; set; }
        public bool? MoneyOrder { get; set; }
        public bool? InfluenceOrder { get; set; }
        public bool? PopulationOrder { get; set; }
        public bool? MoneyChannel { get; set; }
        public bool? InfluenceChannel { get; set; }
        public bool? PopulationChannel { get; set; }

        public static void Bind(DepositDevelopmentOptionDto site, AvailableConstructionDto cursor)
        {
            if (site==null || site.PurchaseChecks!=null) return;
            if (cursor!=null && (cursor.DefinitionName!=site.ExtractorDefinitionName ||
                cursor.IsPositionable!=true || string.IsNullOrWhiteSpace(cursor.DefinitionName))) cursor=null;
            var checks = new DepositPurchaseChecks
            {
                SettlementStatus=cursor?.BuyoutInputs?.SettlementStatus,
                Captured=cursor?.BuyoutInputs?.Captured,
                MoneyOrder=site.CanBuyWithMoney,
                InfluenceOrder=site.CanBuyWithInfluence,
                PopulationOrder=site.CanBuyWithPopulation,
                MoneyChannel=CatalogBuyoutInputs.EvaluateCurrency(cursor,"Money"),
                InfluenceChannel=CatalogBuyoutInputs.EvaluateCurrency(cursor,"Influence"),
                PopulationChannel=CatalogBuyoutInputs.EvaluateCurrency(cursor,"Population")
            };
            if (checks.Captured==true) checks.MoneyChannel=checks.PopulationChannel=false;
            site.PurchaseChecks=checks;
            site.CanBuyWithMoney=checks.MoneyOrder & checks.MoneyChannel;
            site.CanBuyWithInfluence=checks.InfluenceOrder & checks.InfluenceChannel;
            site.CanBuyWithPopulation=checks.PopulationOrder & checks.PopulationChannel;
        }
    }
}
