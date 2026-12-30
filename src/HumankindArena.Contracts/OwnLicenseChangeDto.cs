namespace HumankindArena.Contracts
{
    public sealed class OwnLicenseChangeDto
    {
        public string GameId {get;set;}
        public string LoadId {get;set;}
        public int? Turn {get;set;}
        public int? ViewerEmpireIndex {get;set;}
        public int? OtherEmpireIndex {get;set;}
        public string ActionId {get;set;}
        public string ResourceType {get;set;}
        public string ResourceName {get;set;}
        public string ReviewedQuote {get;set;}
        public int? PreviousPurchasedCount {get;set;}
        public int? PurchasedCount {get;set;}
    }
}
