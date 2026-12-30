using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

internal static class RoutedMatchup
{
    // A routed RequestBattlePreview is positioned on the penultimate
    // tile. Pathfinding does not call either movement order validator.
    internal static bool Separate(BattlePreviewDto p)=>
        p.ApproachPreviewStatus=="Confirmed" &&
        (p.AttackerTileIndex<0 || p.AttackerPositionTileIndex!=p.AttackerTileIndex);

    internal static string GoTo(BattlePreviewDto p)
    {
        if(p.ApproachPreviewStatus is "Unavailable" or "Busy" or "Stale" or "UnderFog" or "NotVisible" or "TimedOut")
            return "unknown";
        if(p.ApproachPreviewStatus=="Omitted" && string.IsNullOrEmpty(p.PathResultStatus))return "omitted";
        if(p.ApproachPreviewStatus is "Confirmed" or "Fail" or "PenultimateMismatch" ||
            p.PathResultStatus is "Success" or "Fail")return "unverified";
        return "unknown";
    }

    internal static string Caption(BattlePreviewDto p)
    {
        const string note=" Pathfinding did not validate a movement attack order.";
        if(p.ApproachPreviewStatus is "Fail" or "PenultimateMismatch")return note;
        if(p.ApproachPreviewStatus!="Confirmed")return "";
        if(!Separate(p))return note;
        if(p is not {ApproachStatus:FieldApproachStatus.PathFound,PathResultStatus:"Success",
            AttackerPositionTileIndex:>=0,AttackerTileIndex:>=0,ResultFrame:>=0,Succeeded:true,
            IsValid:true,EngineValid:true,IsFinished:false,DirectPreviewStatus:"Confirmed"})return " Matchup unverified."+note;
        return FormattableString.Invariant($" Matchup=Confirmed at approach tile {p.AttackerPositionTileIndex}.")+note;
    }
}