using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    // Optional and available only for the player's current earned collection.
    // Entries follow the UI list, including repeated names and empty effect text.
    public sealed class NativeLegacyEffectRow
    {
        public string TraitName { get; set; }
        public string Title { get; set; }
        public string Effects { get; set; }
    }

    public sealed class NativeLegacyTooltip
    {
        public ulong? ViewerEmpireGuid { get; set; }
        public int? CurrentEraIndex { get; set; }
        public string CurrentFactionName { get; set; }
        public List<NativeLegacyEffectRow> Rows { get; set; }
    }

    public sealed partial class NativeEmpireQueryResponse
    {
        public NativeLegacyTooltip CurrentLegacyTooltip { get; set; }
    }
}
