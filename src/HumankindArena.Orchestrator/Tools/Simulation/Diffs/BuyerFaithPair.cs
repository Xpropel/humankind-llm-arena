using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Recheck the existing accepted receipt without changing or re-issuing it.
    internal static bool ExactReplacement(GameActionCommandDto cmd,GameActionResultDto result,
        EmpireCompleteHumanView input,EmpireCompleteHumanView end,SettlementCompleteState previous,
        SettlementCompleteState current,DistrictCompleteState was,DistrictCompleteState now)
    {
        if(FieldIdentity.Visible(end,now.TileIndex) is not {} cell ||
           result.VerificationMessage is not {Length:>0} text)return false;
        var line=SameNameReplacementNote(cmd,result,input,end,previous,current,was,now,cell);
        return line.Length>0 && text.Split(line,StringSplitOptions.None).Length==2 &&
            VerifySimulationStateDiffOutcome(input.Meta.EmpireIndex,cmd,result,input,end)==(OrderOutcomeKind.Applied,text);
    }
}
