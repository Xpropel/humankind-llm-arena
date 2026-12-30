using System.Globalization;
using System.Text;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

// The viewer quote and the expenditure of a project owner are distinct readings.
// This panel never asks the national-project reduction API about a shared work.
public static partial class PlayerProjectCostPanel
{
    private static string Number(decimal? value) =>
        value?.ToString("0.############################", CultureInfo.InvariantCulture) ?? "unknown";
    private static string Flag(bool? value) => value.HasValue ? (value.Value ? "true" : "false") : "unknown";

    public static string? Read(EmpireCompleteHumanView view,string name,ulong? city)
    {
        var wp=view?.WondersAndProjects;
        if (view?.Meta==null || view.Meta.EmpireIndex<0 || view.Meta.SandboxFrame<0 ||
            string.IsNullOrWhiteSpace(name) || name.Any(c=>char.IsWhiteSpace(c) || char.IsControl(c) || c=='`') ||
            view.UnavailableSections is not { Count:0 } || wp?.ArtificialWonders==null ||
            wp.EmpireWideConstructions==null || view.Settlements==null) return null;
        int viewer=view.Meta.EmpireIndex;
        SettlementCompleteState? site=null;
        if (city.HasValue)
        {
            if (!EmpirePreviewChecks.OwnsSettlement(view,city.Value))return null;
            site=view.Settlements.Single(s=>s?.SettlementGuid==city);
            if (site.Status!="City")return null;
        }

        // Both identifiers must be copied from an observed definition. Never
        // construct a parent or a participation identifier by replacing a prefix.
        var cards=wp.ArtificialWonders.Where(w=>w!=null &&
            (w.DefinitionName==name || w.ParticipationDefinitionName==name)).Take(2).ToArray();
        var works=wp.EmpireWideConstructions.Where(p=>p!=null && p.EmpireIndex==viewer &&
            (p.DefinitionName==name || p.ParticipationDefinitionName==name)).Take(2).ToArray();
        if (cards.Length>1 || works.Length>1) return null;
        if (cards.Length+works.Length==0) return HolySiteQuotes(view,name,city);
        var card=cards.SingleOrDefault();
        var work=works.SingleOrDefault();
        if (work!=null && (!work.IsAllocated || work.VisibleSiteOnly!=false ||
            work.Status is "Cancelled" or "BoughtOut" or "Finished" || string.IsNullOrEmpty(work.DefinitionName)))
            return null;
        if (card!=null && string.IsNullOrEmpty(card.DefinitionName))return null;
        if (card!=null && work!=null && (card.DefinitionName!=work.DefinitionName ||
            !card.IsInConstruction || !Owned(card,viewer) || work.IsArtificialWonder==false ||
            !string.IsNullOrEmpty(card.ParticipationDefinitionName) && !string.IsNullOrEmpty(work.ParticipationDefinitionName) &&
                card.ParticipationDefinitionName!=work.ParticipationDefinitionName ||
            card.ProductionCostSource=="L1Ewc" && card.EngineProductionCostExact.HasValue && work.CostExact.HasValue &&
                card.EngineProductionCostExact!=work.CostExact))return null;

        string? action=work?.ParticipationDefinitionName;
        if (string.IsNullOrEmpty(action)) action=card?.ParticipationDefinitionName;
        var text=new StringBuilder();
        text.AppendLine($"## Project cost | E{viewer} T{view.Meta.Turn} F{view.Meta.SandboxFrame}");
        text.AppendLine($"DefinitionName=`{card?.DefinitionName ?? work!.DefinitionName}`");
        if (card?.ProductionCostSource=="EngineDefCost" && card.IsEngineProductionCostExact==true)
            text.AppendLine($"ViewerDefinitionCost={Number(card.EngineProductionCostExact)} Industry (your empire's definition quote).");
        if (work!=null)
        {
            text.AppendLine($"OwnProjectCost={Number(work.CostExact)} Industry | Invested={Number(work.InvestedExact)} | ProductionPerTurn={Number(work.ProductionGainPerTurnExact)}");
            text.AppendLine($"ProductionTimer={Timer(work)} | Frozen={Flag(work.IsFrozen)}");
        }
        else if (card?.ProductionCostSource=="L1Ewc" && card.IsEngineProductionCostExact==true &&
                 card.IsInConstruction && Owned(card,viewer) && !EnginePanelInspector.IsWonderCompletedOrDestroyed(card))
            text.AppendLine($"OwnProjectCost={Number(card.EngineProductionCostExact)} Industry");
        else if (card?.ProductionCostSource!="EngineDefCost" || card.IsEngineProductionCostExact!=true)
            text.AppendLine("ViewerDefinitionCost=unknown");
        if (site!=null)
        {
            // A placement site may differ from a contributing city.
            text.Append($"cityId={site.SettlementGuid} (context only, costs above are empire-wide)");
            if (work!=null)
            {
                var participants=work.ParticipatingSettlementGuids;
                bool? member=work.ParticipantsObserved==true && participants!=null &&
                    participants.Distinct().Count()==participants.Count &&
                    participants.All(id=>EmpirePreviewChecks.OwnsSettlement(view,id))
                    ? participants.Contains(site.SettlementGuid) : null;
                text.Append($" | Participating={Flag(member)}");
                if (!string.IsNullOrEmpty(action) && site.AvailableConstructions!=null)
                {
                    var items=site.AvailableConstructions.Where(a=>a!=null && a.DefinitionName==action).Take(2).ToArray();
                    if (items.Length==1)
                        text.Append($" | ParticipationDefinition=`{items[0].DefinitionName}` | IsAvailable={Flag(items[0].IsAvailable)}");
                }
            }
            text.AppendLine();
        }
        return V065RenderFacts.SanitizeWithWarning(text.ToString().TrimEnd());
    }

    private static string Timer(EmpireWideConstructionDto work) => work.TimerState() switch
    {
        "Frozen"=>"frozen",
        "NoFiniteEstimate"=>"no finite ETA",
        "Finite" when work.RawProductionTimer is int raw=>raw.ToString(CultureInfo.InvariantCulture),
        _=>"unknown"
    };

    private static bool Owned(ArtificialWonderDto card,int viewer) => card.IsClaimedByViewer &&
        card.ClaimerEmpireIndex==viewer && (card.CurrentEmpireIndex==viewer ||
            card.CurrentEmpireIndex is not >=0 && !card.IsBuilt);
}
