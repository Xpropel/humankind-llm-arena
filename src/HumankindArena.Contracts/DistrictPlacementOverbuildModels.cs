namespace HumankindArena.Contracts
{
    public sealed partial class DistrictPlacementOptionDto
    {
        public string OverbuiltDistrictDefinitionName { get; set; }
        public FimsDto OverbuiltDistrictLostFims { get; set; }
        public decimal? OverbuiltDistrictLostFoodNetExact { get; set; }
        public decimal? OverbuiltDistrictLostIndustryNetExact { get; set; }
        public decimal? OverbuiltDistrictLostMoneyNetExact { get; set; }
        public decimal? OverbuiltDistrictLostScienceNetExact { get; set; }
        public decimal? OverbuiltDistrictLostInfluenceNetExact { get; set; }
        public decimal? OverbuiltDistrictLostFaithNetExact { get; set; }
        public decimal? OverbuiltDistrictLostPublicOrderNetExact { get; set; }
        public decimal? OverbuiltDistrictLostPollutionNetExact { get; set; }
        public decimal? OverbuiltDistrictLostFortificationBonusExact { get; set; }
        public decimal? OverbuiltDistrictLostStealthDetectionExact { get; set; }
    }
}
