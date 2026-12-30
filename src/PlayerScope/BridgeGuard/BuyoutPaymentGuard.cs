#nullable disable
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // A direct monetary purchase calls both native Pay methods, including
    // genuine zero components. A queued order calls just one. Population
    // purchases use InvestPopulation on this settlement.
    public static class BuyoutPaymentGuard
    {
        public static bool Matches(string order,string mode,decimal? money,decimal? influence,int? population)
        {
            if (money<0 || influence<0 || population<0 || population==int.MaxValue)return false;
            if (order=="OrderBuyoutAvailableConstructionWithPopulation" || order=="OrderBuyoutConstructionWithPopulationAt")
                return mode=="Population" && population.HasValue && !money.HasValue && !influence.HasValue;
            if (population.HasValue || mode!="Money" && mode!="Influence")return false;
            if (order=="OrderBuyoutAvailableConstruction")return money.HasValue && influence.HasValue;
            return order=="OrderBuyoutConstructionAt" && (mode=="Money"
                ? money.HasValue && !influence.HasValue : influence.HasValue && !money.HasValue);
        }

        public static bool CompletionPaymentsValid(OwnBuyoutCompletionDto receipt)
        {
            if (receipt==null)return false;
            if (receipt.CompletionMoneyPaidExact.HasValue && receipt.CompletionMoneyPaidExact.Value<0m)return false;
            if (receipt.CompletionPopulationInvestedExact.HasValue)
            {
                decimal pop=receipt.CompletionPopulationInvestedExact.Value;
                if (pop<0m || pop>=int.MaxValue || decimal.Truncate(pop)!=pop)return false;
            }
            return true;
        }

        public static bool Bound(GameActionCommandDto command,OwnBuyoutCompletionDto receipt)
        {
            if (receipt==null || !CompletionPaymentsValid(receipt))return false;
            if (receipt.Project!=null)return BoundProject(command,receipt);
            bool hasCompletion=receipt.CompletionMoneyPaidExact.HasValue || receipt.CompletionPopulationInvestedExact.HasValue;
            if (!receipt.MoneyPaidExact.HasValue && !receipt.InfluencePaidExact.HasValue && !receipt.PopulationInvested.HasValue)
                return !hasCompletion;
            if (command?.Parameters==null || !command.Parameters.TryGetValue("currency",out var currency) ||
                receipt.HasBeenBuyWith!=currency || receipt.OrderCurrencyType!=(currency=="Population"?null:currency) ||
                !Matches(receipt.OrderType,currency,receipt.MoneyPaidExact,receipt.InfluencePaidExact,receipt.PopulationInvested))
                return false;
            bool direct=receipt.OrderType=="OrderBuyoutAvailableConstruction" ||
                receipt.OrderType=="OrderBuyoutAvailableConstructionWithPopulation";
            return command.ActionType==(direct?"buyout_available_construction":"buyout_construction");
        }

        private static bool BoundProject(GameActionCommandDto command,OwnBuyoutCompletionDto receipt)
        {
            var project=receipt.Project;
            var p=command?.Parameters;
            if (p==null || receipt.ConstructionId==0)return false;
            bool direct=command.ActionType=="buyout_available_construction" &&
                receipt.OrderType=="OrderBuyoutAvailableConstructionWithPopulation" &&
                p.Count==3 && p.TryGetValue("constructibleName",out var item) && item==receipt.DefinitionName;
            bool queued=command.ActionType=="buyout_construction" &&
                receipt.OrderType=="OrderBuyoutConstructionWithPopulationAt" &&
                p.TryGetValue("constructionIndex",out var index) && index=="0" &&
                p.TryGetValue("constructionId",out var id) &&
                id==receipt.ConstructionId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return (direct || queued) && command.ActionId==receipt.ActionId &&
                !string.IsNullOrWhiteSpace(command.ActionId) &&
                !receipt.CompletionMoneyPaidExact.HasValue && !receipt.CompletionPopulationInvestedExact.HasValue &&
                receipt.OrderCurrencyType==null && receipt.HasBeenBuyWith==null && !receipt.Completed.HasValue &&
                !receipt.HasBeenBoughtOut.HasValue && receipt.FailureFlags==null && !receipt.TileIndex.HasValue &&
                !string.IsNullOrWhiteSpace(project.DefinitionName) && !string.IsNullOrWhiteSpace(receipt.DefinitionName) &&
                project.DefinitionName!=receipt.DefinitionName && project.Status=="Finished" &&
                project.BuyOutType=="Population" && project.FailureFlags=="None" &&
                Matches(receipt.OrderType,project.BuyOutType,receipt.MoneyPaidExact,receipt.InfluencePaidExact,receipt.PopulationInvested) &&
                project.PopulationBoughtOutPaidExact==receipt.PopulationInvested &&
                p.TryGetValue("currency",out var currency) && currency==project.BuyOutType &&
                p.TryGetValue("settlementGuid",out var settlement) && receipt.SettlementGuid!=0 &&
                settlement==receipt.SettlementGuid.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public static bool Settled(decimal? before,decimal? after,decimal? sent)
        {
            if (!before.HasValue || !after.HasValue || !sent.HasValue || sent<0)return false;
            try {return before.Value-after.Value==sent.Value;}
            catch (System.OverflowException ex)
            {
                System.Diagnostics.Trace.TraceWarning("BuyoutPaymentGuard.Settled overflow: " + ex.GetType().Name);
                return false;
            }
        }
    }
}
