using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A reservation does not grant Fame. Use only this viewer's post-claim
    // card, without carrying an earlier eligibility quote into the receipt.
    internal static string ClaimFamePreview(int viewer,EmpireCompleteHumanView after,ArtificialWonderDto card)
    {
        const string unavailable="First-owner Fame preview unavailable";
        if(viewer<0 || after?.Meta is not {IsAlive:true,WorldSeed:null} m || m.EmpireIndex!=viewer ||
           after.UnavailableSections is not {Count:0} ||
           card is not {Status:"Claimed",IsClaimedByViewer:true,IsBuilt:false,IsInConstruction:false,
               BuiltTileIndex:-1,FameSource:"FirstOwnerAddFame",FirstOwnerFameBaseAmount:int amount} ||
           amount<0 || amount==int.MaxValue || card.ClaimerEmpireIndex!=viewer ||
           card.ClaimedByEmpireIndex!=viewer || card.CurrentEmpireIndex!=viewer ||
           card.FameOnFirstCompletion is float first && first!=amount || card.FameReward is float reward && reward!=amount ||
           string.IsNullOrWhiteSpace(card.DefinitionName) || after.WondersAndProjects?.ArtificialWonders?.Where(x=>
               string.Equals(x?.DefinitionName,card.DefinitionName,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray()
               is not [var only] || !ReferenceEquals(only,card))return unavailable;
        return EnginePanelInspector.FirstOwnerFameLabel(card);
    }
}
