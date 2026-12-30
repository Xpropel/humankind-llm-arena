using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    private static int CurrentOrderSite(EmpireCompleteHumanView view,SettlementCompleteState city,
        GameActionCommandDto cmd,string name,int tile)
    {
        if (!CurrentSite(view,city,tile,out int territory) || city.ConstructionQueue.Any(q => q.TargetTileIndex == tile))
            throw new QueueInputException("PlacementUnverified", "The selected site is no longer open in this city.");
        if(cmd.ActionType=="enqueue_construction")CheckExtractorSelection(view,city,name,tile,true);
        return territory;
    }

    private static void CheckExtractorSelection(EmpireCompleteHumanView view,SettlementCompleteState city,
        string name,int tile,bool executing)
    {
        int width=view.Meta.WorldWidth;
        if(ExtractorPlacementCheck.Unconfirmed(city,name,tile,width) is not string issue)return;
        string status=executing?"No order sent for this step.":"No order sent.";
        throw new QueueInputException("PlacementUnverified",
            $"{name} ({tile%width},{tile/width}) in city {city.SettlementGuid} at F{view.Meta.SandboxFrame}. {issue} {status} Refresh the city menu.");
    }
}
