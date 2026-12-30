using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Supplemental text after the local refusal. No dispatch, position query or
    // cross-army timer inference. A running toggle is not an instruction to resume.
    internal static string AnnexConflictReadback(int seat,int turn,LlmToolCall call,
        GameActionCommandDto cmd,EmpireCompleteHumanView v,string refusal)
    {
        if (call.Name!="use_affinity" || string.IsNullOrWhiteSpace(call.Id) || call.Id!=cmd.ActionId ||
            cmd.ActionType!="use_affinity_ability" || cmd.Parameters is not {Count:4} p ||
            p.GetValueOrDefault("ability")!=AffinityChoices.Expansionist ||
            v?.Meta is not {IsAlive:true,Turn:>0,EmpireIndex:>=0,SandboxFrame:>=0,SeatObservationSequence:>0,WorldSeed:null} m ||
            m.EmpireIndex!=seat || m.Turn!=turn || m.CapturedAtUtc==default ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) || v.UnavailableSections is not {Count:0} ||
            v.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} cells,ExploredTerritories:{} territories} ||
            cells.Any(h=>h==null) || territories.Any(t=>t==null) ||
            v.Military?.OwnArmies is not {} armies || armies.Any(a=>a==null))return "";

        bool Known(ArmyCompleteState a) => a.OwnCondition?.OwnRosterVerified==true &&
            cells.Count(t=>t.TileIndex==a.TileIndex)==1 &&
            FieldIdentity.Visible(v,a.TileIndex) is {} h && h.Column==a.Column && h.Row==a.Row &&
            h.TerritoryIndex==a.TerritoryIndex && (h.VisibleArmyGuid is not >0 || h.VisibleArmyGuid==a.ArmyGuid);

        if (!TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args) || args.Count!=2 ||
            args.GetValueOrDefault("ability")!=AffinityChoices.Expansionist ||
            AffinityChoices.Selected(v,AffinityChoices.Expansionist,p) is not
                {Annexing:false,FailureFlags:"ActionAlreadyPerformedByAnOtherArmy"} blocked ||
            p.GetValueOrDefault("armyGuid")!=blocked.TargetId.ToString(CultureInfo.InvariantCulture) ||
            args.GetValueOrDefault("armyId")!=p["armyGuid"] ||
            FieldIdentity.Army(v,blocked.TargetId) is not {} actor || !Known(actor) ||
            p.GetValueOrDefault("expectedOrigin")!=actor.TileIndex.ToString(CultureInfo.InvariantCulture) ||
            string.IsNullOrWhiteSpace(actor.State) || actor.State!=p.GetValueOrDefault("expectedState") ||
            refusal!="ERROR [AffinityAbilityUnavailable]: "+AffinityChoicePanel.Describe(v,blocked))return "";

        string fact="Another army is already performing this action.";
        if (armies.Where(a=>a.State=="StealingTerritory").Take(2).ToArray() is [var other] &&
            other.ArmyGuid!=actor.ArmyGuid && other.OwnerEmpireIndex==seat && Known(other) &&
            ArmyActionTime.OwnAnnexation(v,other) is {Left:>0} &&
            v.EraAndCulture.AffinityTargets.Targets.Where(q=>q.Annexing==true).Take(2).ToArray() is [var active] &&
            active.TargetId==other.ArmyGuid && AffinityChoices.Ready(active))
            fact=FormattableString.Invariant($"F{m.SandboxFrame} shows your armyId={other.ArmyGuid} already annexing.");
        return "\nNo order sent for this request. "+fact+
            " Repeating an active army requests cancellation. Recheck view_panel(tab=\"cultures\").";
    }
}
