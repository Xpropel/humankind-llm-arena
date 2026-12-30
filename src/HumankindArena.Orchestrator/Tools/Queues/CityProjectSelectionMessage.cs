using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    // An empire's placement action and a city's construction menu are separate
    // reads. This branch runs before any preview or dispatch for this request.
    internal static string ProjectSelectionMessage(EmpireCompleteHumanView view,ulong cityId,string name)
    {
        const string fallback="Select a current project in this city's construction menu.";
        if (view?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,EmpireIndex:>=0,SandboxFrame:>=0,SeatObservationSequence:>0} m ||
            view.UnavailableSections?.Count!=0 || cityId==0 || string.IsNullOrWhiteSpace(name) ||
            view.Settlements==null || view.Settlements.Any(c=>c==null) ||
            view.Settlements.Where(c=>c.SettlementGuid==cityId).Take(2).ToArray() is not [var city] ||
            city.Status!="City" || city.AvailableConstructions==null || city.AvailableConstructions.Any(x=>x==null) ||
            city.AvailableConstructions.Where(x=>x.DefinitionName==name).Take(2).ToArray() is not [var row] ||
            row is not {IsAvailable:false,IsEmpireWideConstruction:true,IsPositionable:true,IsArtificialWonder:true} ||
            row.ProviderEmpireIndex < -1 || row.ProviderEmpireIndex>=0 && row.ProviderEmpireIndex!=m.EmpireIndex ||
            row.IsSharedParticipation==true ||
            view.WondersAndProjects?.ArtificialWonders==null || view.WondersAndProjects.ArtificialWonders.Any(x=>x==null) ||
            view.WondersAndProjects.ArtificialWonders.Where(x=>x.DefinitionName==name).Take(2).ToArray() is not [var card] ||
            card is not {IsClaimedByViewer:true,Status:"Claimed",CanPlaceNow:true,PlacementCheckKnown:true,
                IsBuilt:false,IsInConstruction:false,BuiltTileIndex:-1} ||
            card.ClaimerEmpireIndex!=m.EmpireIndex || card.ClaimedByEmpireIndex!=m.EmpireIndex)return fallback;
        string flags=row.FailureFlags switch{
            "NoValidTileInRegion|ConstructionInsideBattle" or "ConstructionInsideBattle|NoValidTileInRegion"
                =>" (NoValidTileInRegion, ConstructionInsideBattle)",
            "NoValidTileInRegion"=>" (NoValidTileInRegion)",
            "ConstructionInsideBattle"=>" (ConstructionInsideBattle)",
            _=>""
        };
        return $"Empire CanPlaceNow=true. City IsAvailable=false{flags}. No site preview requested. No order sent. "+
            $"Check view_panel(tab=\"cities\",targetId=\"{cityId}:catalog\") before changing coordinates. Queue below is from F{m.SandboxFrame} before this check.";
    }
}
