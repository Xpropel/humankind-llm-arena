using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    // The footprint can contain many coordinates even though no wonder list was returned.
    private static void ExplainWonderCard(StringBuilder sb, EmpireCompleteHumanView v, SettlementCompleteState city,
        ArtificialWonderDto card, string? cityId, string item, bool compact)
    {
        var m=v.Meta;
        if (m is not {BridgeVersion:"0.6.20",IsAlive:true,EmpireIndex:>=0,Turn:>0,SandboxFrame:>=0,
                SeatObservationSequence:>0,WorldSeed:null} || m.EmpireIndex>=m.NumberOfMajorEmpires ||
            m.CapturedAtUtc==default || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections is not {Count:0} || !v.Map.HexTilesIncluded ||
            city.Status!="City" || city.SettlementGuid==0 ||
            cityId!=city.SettlementGuid.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
            v.Settlements.Count(s=>s?.SettlementGuid==city.SettlementGuid)!=1 ||
            card is not {Status:"Unclaimed",ClaimCheckKnown:true,IsClaimedByViewer:false,IsBuilt:false,IsInConstruction:false,
                ClaimerEmpireIndex:null,ClaimedByEmpireIndex:null,CurrentEmpireIndex:null,PlacementSettlementGuid:0} ||
            item!=card.DefinitionName || !item.StartsWith("Extension_ArtificialWonder_",StringComparison.Ordinal) ||
            item.Length>160 || !item.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_') ||
            v.WondersAndProjects.EmpireWideConstructions?.Any(p=>p==null || p.EmpireIndex==m.EmpireIndex &&
                p.IsAllocated && string.Equals(p.DefinitionName,item,StringComparison.OrdinalIgnoreCase))!=false) return;

        string label=FormattableString.Invariant($"[Wonder card T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame} O{m.SeatObservationSequence} cityId={city.SettlementGuid}]");
        string footprint=compact?"":"Footprint coordinates describe the city. ";
        sb.Insert(0,$"{label} {card.DefinitionName} is unclaimed. {footprint}No wonder site verified. " +
            "Check `view_panel(tab=\"wonders\")` for claim status. If you claim it, recheck sites with " +
            "`map_city` using the same cityId and previewItem without x or y." + Environment.NewLine);
    }

    private static void ExplainEmptySites(StringBuilder sb,AvailableConstructionDto ac,bool live,bool live0620,int queuedSites)
    {
        bool emptyLive = live && ac.ValidPlacementTileOrder == "EngineEvaluation" &&
            ac.ValidPlacementTilesTotalCount == 0 && ac.ValidPlacementTilesTruncated == false &&
            ac.ValidPlacementTiles is { Count: 0 };
        sb.AppendLine(emptyLive
            ? "- The current evaluation returned zero sites for this item before this panel applied its filters."
            : "- No additional site for this item is listed after the panel checks.");
        if (queuedSites > 0)
        {
            sb.AppendLine("- AlreadyQueuedMapSites counts this city's queue entries with coordinates across all items. " +
                "A queued cell is reserved. ReplacesBuiltHexes counts listed candidates over built districts.");
            if (live0620 && live)
                sb.AppendLine("- To inspect a queued cell, repeat map_city with the same cityId and previewItem plus x and y.");
        }
    }
}
