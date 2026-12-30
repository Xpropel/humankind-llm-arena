using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A post-ticket observation is labelled with its own frame. Do not turn it
    // into a flag on the earlier order or interpret a formation-wide warning
    // as a per-target decision.
    internal static string DirectCheckDetail(GameActionResultDto receipt)
    {
        if(receipt.Succeeded || receipt.IsTimeout || receipt.OrderType!="OrderCreateBattle" ||
            string.IsNullOrWhiteSpace(receipt.PostOrderResponse) ||
            receipt.ValidationStatus!="Rechecked" || receipt.ValidationFrame is not >=0 ||
            receipt.ValidationReadings is not {Count:>0} rows)return "";
        var creation=rows.Where(x=>x?.Source=="DepartmentOfBattles.ValidateBattleCreation").Take(2).ToArray();
        var foreign=rows.Where(x=>x?.Source=="DepartmentOfForeignAffairs.HasAttackDiplomaticAbility").Take(2).ToArray();
        if(creation.Length!=1 || creation[0].Accepted is not bool check || foreign.Length>1 ||
            !check && foreign.Length!=0)return "";
        string detail=$" A separate native check at frame {receipt.ValidationFrame} returned ValidateBattleCreation={check}.";
        if(foreign.Length==1 && foreign[0].Accepted is bool permitted)
            detail+=$" HasAttackDiplomaticAbility={permitted} for this visible target.";
        if(!check)
            detail+=" PublicReason=unknown (boolean-only validator; no hidden blocker inspected).";
        return detail+" Visibility/war/adjacency alone do not prove DirectOrderValid=true or GoToOrderValid=true. This later observation does not identify the earlier ticket's exact cause.";
    }
}
