using System.Text;
using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

internal static partial class LiveFormationPanel
{
    // ReadAsync has already checked the own roster, site binding and visible tile.
    // Only suggest a terrain read on the same frame. It never checks a neighbor's eligibility.
    private static bool SuggestCampTerrain(EmpireCompleteHumanView view,ArmyCompleteState army,FormationMenu menu)
    {
        if (menu.CurrentSettlementSite is not {CreateCamp:null,CampPrice:null,FoundCity:not null} site ||
            !SettlementSiteScope.HasCampButton(menu) ||
            view.Meta is not {IsAlive:true,WorldSeed:null,SeatObservationSequence:>0} m ||
            site.Frame!=m.SandboxFrame || menu.Frame!=m.SandboxFrame || menu.Selection.FromFrame!=m.SandboxFrame ||
            view.UnavailableSections is not {Count:0} || army.OwnCondition?.OwnRosterVerified!=true ||
            army.Units.Count!=army.UnitsTotalCount || army.TerritoryIndex<0 || m.WorldWidth<2 || m.WorldHeight<2 ||
            view.Map.ExploredHexTiles.Where(h=>h?.Column==army.Column && h.Row==army.Row).Take(2).ToArray()
                is not [{VisibilityState:"LiveVisible"} cell] ||
            cell.TileIndex!=army.TileIndex || cell.TerritoryIndex!=army.TerritoryIndex ||
            view.Map.ExploredTerritories is not {} lands)return false;
        return lands.Where(t=>t?.TerritoryIndex==army.TerritoryIndex).Take(2).ToArray()
            is [{OwnerEmpireIndex:-1,Claimed:false,SettlementGuid:0}];
    }

    // The army, menu and permitted flag sets have been matched in ReadAsync.
    // A missing placement reading reveals neither a failure nor its cause.
    private static void AppendPlacementChecks(StringBuilder sb,EmpireCompleteHumanView view,
        ArmyCompleteState roster,FormationMenu response)
    {
        ulong id=roster.ArmyGuid;
        if (response.CurrentSettlementSite is {} site)
        {
            string Report(List<EngineFlags>? parts)=>parts==null?"unavailable":
                parts.All(p=>p.Names.Length==0)?"None":string.Join("|",parts.SelectMany(p=>p.Names));
            sb.AppendLine($"Current site only ({roster.Column},{roster.Row}), F{site.Frame}. Native direct placement flags for found_outpost(mode=direct).");
            sb.AppendLine($"- CreateCamp (convertIntoCity=false): {Report(site.CreateCamp)}");
            bool compare=SuggestCampTerrain(view,roster,response);
            if (compare)
                sb.AppendLine("  Camp eligibility here is unknown. No camp site quote. FoundCity is a separate check. General amounts do not price this tile.");
            else if (site.CreateCamp==null)
                sb.AppendLine("  Camp eligibility here is unknown. A successful route or general check cannot confirm direct placement. "+
                    "Prefer a visible site where the current army reports CreateCamp flags and a site quote.");
            else if (site.CampPrice!=null)
            {
                sb.AppendLine("  "+SitePrice(site.CampPrice)+". Recheck after a settlement change.");
                sb.AppendLine("  Use the site quote for direct placement. General button amounts below are separate checks and add no charges to this quote.");
            }
            else
                sb.AppendLine($"  Camp site quote unavailable.{FormatCampShortfallHint(view,roster,site.CreateCamp,response)}");
            sb.AppendLine($"- FoundCity (convertIntoCity=true): {Report(site.FoundCity)}");
            sb.AppendLine("  "+FoundingMovement.PlacementNote(view,id,roster.TileIndex));
            if (WaterCampCheck(view,roster,response))
                sb.AppendLine("This army is on water. Both camp checks report a seafaring restriction. "+
                    "A route to a visible land tile does not confirm camp placement. If you move ashore separately, "+
                    $"check where the army stops and refresh actions:army:{id} before trying mode=direct on its current tile.");
            else if (compare)
                sb.AppendLine($"Compare terrain with map_hex(x={roster.Column},y={roster.Row},radius=1). A route only checks movement. A move alone never establishes a camp. "+
                    $"Before retrying, look for a fresh CreateCamp reading and site quote in actions:army:{id}.");
            else if(site.CreateCamp==null)
                sb.AppendLine("A move alone never establishes a camp. Check the army's new tile and refresh its actions before choosing direct placement.");
            else
                sb.AppendLine("The army menu checks button availability without a selected tile. Neither check tests another destination. "+
                    "For a different visible site, mode=move with maxTurns requests a move-and-found order.");
            if (site.CreateCamp is {Count:>0} && site.CreateCamp.All(f=>f.Names.Length==0) &&
                response.Buttons.Where(b=>b.Name=="Move").Take(2).ToArray() is [var move] &&
                move.Ready==false && move.OwnRestrictions.Contains("NotEnoughMovement"))
                sb.AppendLine("The Move check lacks movement points. The direct CreateCamp check on this tile has no reported placement flags.");
        }
        else if(response.Buttons.Any(b=>b.Name=="CreateCamp"))
            sb.AppendLine("No current camp site reading. The general CreateCamp check cannot confirm a tile.");
    }
}
