using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class PowerInvestorDto
    {
        [NativeSentinel("Unset viewer empire index sentinel (-1 = unknown/unbound).")]
        public int ViewerEmpireIndex { get; set; } = -1;
        [NativeSentinel("Unset turn sentinel (-1 = unknown/unbound).")]
        public int Turn { get; set; } = -1;
        // Own NumberOfResourceDepositInvestmentDone. A missing reading is not an unused ability.
        public int? CompletedInvestments { get; set; }
        public float? Stock { get; set; }
        public decimal? StockExact { get; set; }
        public float? Threshold { get; set; }
        public decimal? ThresholdExact { get; set; }
        public float? InfluenceCost { get; set; }
        public decimal? InfluenceCostExact { get; set; }
        public string FailureFlags { get; set; }
        public List<InvestmentQuoteDto> Deposits { get; set; } = new List<InvestmentQuoteDto>();
    }

    public sealed class InvestmentQuoteDto
    {
        [NativeSentinel("Unset viewer empire index sentinel (-1 = unknown/unbound).")]
        public int ViewerEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid or unowned owner empire index sentinel (-1 = unknown/unowned).")]
        public int OwnerEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid tile index sentinel (-1 = unavailable).")]
        public int TileIndex { get; set; } = -1;
        [NativeSentinel("Native invalid resource deposit index sentinel (-1 = unavailable).")]
        public int DepositIndex { get; set; } = -1;
        public string Resource { get; set; }
        public string Outcome { get; set; }
        public string FailureFlags { get; set; }
        public string AffinityFlags { get; set; }
        public float? MoneyGain { get; set; }
        public decimal? MoneyGainExact { get; set; }
        public float? OwnerMoneyGain { get; set; }
        public decimal? OwnerMoneyGainExact { get; set; }
        public float? TradeRoads { get; set; }
        public decimal? TradeRoadsExact { get; set; }
        public float? PatronageGain { get; set; }
        public decimal? PatronageGainExact { get; set; }
        public float? LifetimeGain { get; set; }
        public decimal? LifetimeGainExact { get; set; }
        public float? InfluenceCost { get; set; }
        public decimal? InfluenceCostExact { get; set; }
    }
}
