using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    internal static string AmbiguousPreviewHelp(EmpireCompleteHumanView view,int seat,int turn,
        BattlePreviewRequestDto request,BattlePreviewDto preview)
    {
        if(preview is not {Succeeded:false,IsValid:false,UnavailableReason:"AmbiguousTarget"} ||
            request is not {ArmyGuid:>0,TargetTileIndex:>=0,TargetGuid:0,TargetArmyGuid:0,
                TargetSettlementGuid:0,TargetDistrictGuid:0} ||
            view?.Meta is not {} m || seat!=m.EmpireIndex || turn!=m.Turn ||
            request.ExpectedGameId!=m.GameId || request.ExpectedLoadId!=m.LoadId || request.ExpectedTurn!=m.Turn ||
            !PlayerViewBoundary.Matches(seat,request,preview) ||
            view.Military?.OwnArmies?.Where(a=>a?.ArmyGuid==request.ArmyGuid).Take(2).ToArray() is not [var actor] ||
            actor.OwnerEmpireIndex!=seat || actor.OwnCondition?.OwnRosterVerified!=true ||
            FieldIdentity.Visible(view,actor.TileIndex) is not {} origin || origin.VisibleArmyGuid!=actor.ArmyGuid ||
            origin.Column!=actor.Column || origin.Row!=actor.Row)return "";
        if(preview.ResultFrame==m.SandboxFrame &&
            LiveMapDatabase.VisiblePreviewChoices(view,request.TargetTileIndex) is {Length:>0} options)
            return "\n"+options;
        return "\nRefresh map_hex at the selected position. Use one current visible target ID and omit coordinates.";
    }
}
