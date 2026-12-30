using System.Globalization;
using System.Text;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

public static partial class PlayerProjectCostPanel
{
    // A holy site can have a price in each city before an empire-wide project row exists.
    // Read just the selected city cards. Never derive a project timer or participation.
    public static bool HolySiteCard(AvailableConstructionDto? card,int viewer) =>
        viewer>=0 && card is {Category:"HolySite",IsHolySite:true,IsPositionable:true,
            IsEmpireWideConstruction:true,IsArtificialWonder:false,IsSharedParticipation:false,IsWondrous:false} &&
        (card.ProviderEmpireIndex==-1 || card.ProviderEmpireIndex==viewer) &&
        card.DefinitionName is {Length:>0 and <=160} name &&
        name.All(ch=>char.IsAsciiLetterOrDigit(ch) || ch=='_');

    private static string? HolySiteQuotes(EmpireCompleteHumanView view,string name,ulong? city)
    {
        if(view.Meta is not {IsAlive:true,WorldSeed:null,Turn:>0,SeatObservationSequence:>0} m ||
           m.CapturedAtUtc==default || string.IsNullOrEmpty(m.GameId) || string.IsNullOrEmpty(m.LoadId) ||
           !Version.TryParse(m.BridgeVersion,out var version) || version<new Version(0,6,20) ||
           view.WondersAndProjects.ArtificialWonders.Any(c=>c==null) ||
           view.WondersAndProjects.EmpireWideConstructions.Any(c=>c==null))return null;
        var rows=new List<string>();
        foreach(var s in view.Settlements)
        {
            if(s==null)return null;
            if(city.HasValue && city.Value!=s.SettlementGuid || s.Status!="City")continue;
            if(s.AvailableConstructions==null || s.ConstructionQueue==null ||
               s.AvailableConstructions.Any(c=>c==null) ||
               s.ConstructionQueue.Any(q=>q==null || q.DefinitionName==name))return null;
            var matches=s.AvailableConstructions.Where(a=>a.DefinitionName==name).Take(2).ToArray();
            if(matches.Length==0)continue;
            if(matches is not [var card] || !EmpirePreviewChecks.OwnsSettlement(view,s.SettlementGuid) ||
               !HolySiteCard(card,m.EmpireIndex) || card.ProductionCostExact is <0)return null;
            // Only a matching pair is a displayed duration. Suppress estimates and sentinels.
            string turns=card.IsAvailable && card.NumberOfProductionTurns is int t && t>=0 && t<int.MaxValue &&
                card.ExactTurnsToBuild==t?t.ToString(CultureInfo.InvariantCulture):"unknown";
            rows.Add(FormattableString.Invariant($"cityId={s.SettlementGuid} | CityCardCost={Number(card.ProductionCostExact)} Industry | Available={Flag(card.IsAvailable)} | CityCardTurns={turns}"));
        }
        if(rows.Count==0)return null;
        var result=new StringBuilder();
        result.AppendLine(FormattableString.Invariant($"## Holy site | E{m.EmpireIndex} T{m.Turn} F{m.SandboxFrame} | City catalog"));
        result.AppendLine($"DefinitionName=`{name}`");
        result.AppendLine("Each row is a city quote. Project start, investment, completion date and placement are unconfirmed.");
        foreach(var row in rows)result.AppendLine(row);
        result.Append("Check candidate sites with map_city(cityId=\"<cityId>\",previewItem=\""+name+"\",x=<x>,y=<y>).");
        return V065RenderFacts.SanitizeWithWarning(result.ToString());
    }
}
