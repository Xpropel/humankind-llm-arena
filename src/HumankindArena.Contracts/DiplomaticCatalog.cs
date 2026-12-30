using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class AgreementCatalogEntry
    {
        public string Category { get; set; }
        public int Level { get; set; }
        public string Ability { get; set; }
    }

    public sealed partial class DiplomacyCompleteState
    {
        public List<AgreementCatalogEntry> AgreementCatalog { get; set; }
        public List<string> MinorTreatyNames { get; set; }
    }
}
