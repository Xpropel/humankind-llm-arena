using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static string CatalogPurchaseReadback(GameActionCommandDto cmd,EmpireCompleteHumanView before,
        EmpireCompleteHumanView current,ulong id,string currency)
    {
        var a=cmd.Parameters;
        if (string.IsNullOrWhiteSpace(cmd.ActionId) || a.ContainsKey("review") ||
            !a.TryGetValue("constructibleName",out string? name) || string.IsNullOrWhiteSpace(name) ||
            before.Meta.EmpireIndex<0 || before.UnavailableSections?.Count!=0 ||
            before.Meta.Turn!=current.Meta.Turn)return "";
        bool located=a.TryGetValue("tileIndex",out var raw);
        string site="";
        if(located)
        {
            if (!int.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out var tile) ||
                before.Meta.WorldWidth!=current.Meta.WorldWidth || before.Meta.WorldHeight!=current.Meta.WorldHeight ||
                !PurchaseSite(before,id,tile) || !PurchaseSite(current,id,tile))return "";
            site=$" tile={tile}";
        }
        AvailableConstructionDto? Find(EmpireCompleteHumanView frame)
        {
            if (frame.Settlements?.Where(c=>c?.SettlementGuid==id).Take(2).ToArray() is not [var city] ||
                city.AvailableConstructions?.Where(c=>c?.DefinitionName==name).Take(2).ToArray() is not [var row] ||
                row.IsPositionable!=located || row.ProviderEmpireIndex< -1 ||
                row.ProviderEmpireIndex>=0 && !DiplomaticViewerRules.KnowsMajor(frame.Meta,row.ProviderEmpireIndex))
                return null;
            return row;
        }
        var first=Find(before);var latest=Find(current);
        if(first==null || latest==null || first.Category!=latest.Category ||
            first.ProviderEmpireIndex!=latest.ProviderEmpireIndex)return "";
        string prior=CatalogObservation(before,before.Settlements.Single(c=>c.SettlementGuid==id),first,currency);
        string next=CatalogObservation(current,current.Settlements.Single(c=>c.SettlementGuid==id),latest,currency);
        if(next.Length==0)return "";
        string prefix=prior.Length==0 ? "" : $" Snapshot F{before.Meta.SandboxFrame} {prior}.";
        return $" Catalog cityId={id}{site} {name}."+prefix+$" Later observation F{current.Meta.SandboxFrame} {next}."+
            " These are menu readings. They do not establish the rejection cause.";
    }
}
