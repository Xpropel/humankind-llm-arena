using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // An allocated slot identifies an editor. Submission assigns IsForced and
    // ProposedAtTurn later, so even a populated draft value from a legacy run
    // cannot identify an incoming offer or a deadline.
    public static string SurrenderIdentity(SurrenderPropositionDto row)
    {
        string Seat(int id)=>id>=0?$"E{id}":"unknown";
        string parties=$"Winner={Seat(row.WinnerEmpireIndex)}, Loser={Seat(row.LoserEmpireIndex)}, "+
            $"EmpireToFill={Seat(row.EmpireToFill)}, Status={row.Status}";
        if (SurrenderSelection.IsDraft(row))
        {
            string role=SurrenderSelection.ForceSlot(row)?"winner setting terms":"side offering to surrender";
            return $"{parties}, private draft ({role}), not submitted";
        }
        if (SurrenderSelection.ReplyEmpire(row) is not int actor)return $"{parties}, reply direction unknown";
        int sender=actor==row.LoserEmpireIndex?row.WinnerEmpireIndex:row.LoserEmpireIndex;
        return $"{parties}, Forced={row.IsForced}, sender E{sender}, reply by E{actor}";
    }

    public static string NegotiationReason(EmpireCompleteHumanView view,MajorDiplomaticRelationDto r,string action)
    {
        if (action is not ("ProposeEndWarTreaty" or "StartToFillSurrenderProposition" or "ProposeToSurrender") ||
            !LiveSocietyReadout.Current(view) || r.IsAtWar!=true)return "";
        string reason=string.Join(" ",NegotiationLocks(view,r,true,action));
        return reason.Length==0 ? "" : " "+reason;
    }

    // BaseDiplomaticState.CheckPrerequisitesFor uses the same failure mask for
    // opposite slot requirements on start vs submission. Interpret each flag
    // only for its own operation and the current viewer-bound relation.
    private static IEnumerable<string> NegotiationLocks(EmpireCompleteHumanView view,MajorDiplomaticRelationDto r,
        bool detail,string? selected=null,bool omitSurrenderGloss=false)
    {
        int me=view.Meta.EmpireIndex,peer=r.OtherEmpireIndex;
        if (r.Conflict==null || !DiplomaticViewerRules.ConflictVisible(view.Meta,r) ||
            r.AvailableActions==null || DiplomaticViewerRules.PartialContact(r))yield break;
        bool Has(string action,string flag)=>(selected==null || action==selected) &&
            r.AvailableActions.Any(x=>x!=null && x.Action==action && !x.IsAvailable &&
            x.FailureFlags?.Split(',').Any(f=>f.Trim()==flag)==true);
        const string peace="ProposeEndWarTreaty", start="StartToFillSurrenderProposition", send="ProposeToSurrender";
        if (r.Conflict.RelationState=="VassalToExternal" || r.DiplomaticState=="VassalToExternal")
        {
            if (Has(peace,"WrongDiplomaticAction") || Has(start,"WrongDiplomaticAction") || Has(send,"WrongDiplomaticAction"))
            {
                string link=selected!=null && r.Conflict.KnownPartnerLiege is int liege && liege!=me ?
                    $" Their known liege is E{liege}." : "";
                yield return $"WrongDiplomaticAction · linked war with E{peer}. This pair cannot negotiate a separate peace.{link}";
            }
            yield break;
        }
        if (r.Conflict.RelationState!="War")yield break;
        if (!detail && r.WarInitiatorEmpireIndex>=0 && (r.WarInitiatorEmpireIndex==me || r.WarInitiatorEmpireIndex==peer) &&
            r.WarStartingTurn>=0 && r.WarStartingTurn<=view.Meta.Turn)
            yield return $"War started by E{r.WarInitiatorEmpireIndex} on T{r.WarStartingTurn}";
        string[] controls=[peace,start,send];
        var blocked=controls.Where(a=>Has(a,"WrongForceOtherToSurrenderState")).ToArray();
        if (blocked.Length>0)
            yield return $"WrongForceOtherToSurrenderState · a forced-surrender step blocks {string.Join(", ",blocked)}. "+
                "This flag gives no initiator or deadline.";
        var opening=new[]{peace,start}.Where(a=>Has(a,"WrongSurrenderToOtherState")).ToArray();
        if (opening.Length>0)
            yield return $"WrongSurrenderToOtherState · your surrender editor is already open. It blocks {string.Join(", ",opening)}.";
        if (Has(send,"WrongSurrenderToOtherState"))
            yield return omitSurrenderGloss
                ? "WrongSurrenderToOtherState · ProposeToSurrender needs your open surrender editor."
                : "WrongSurrenderToOtherState · ProposeToSurrender needs your open surrender editor " + WarNegotiations.ProposeToSurrenderGloss + ".";
        if (!detail)yield break;
        if (Has(send,"WrongOnGoingSurrenderState") || Has(start,"WrongOnGoingSurrenderState"))
            yield return "WrongOnGoingSurrenderState · another surrender step prevents opening or sending terms.";
        if (blocked.Length==0 && (opening.Length>0 || Has(send,"WrongSurrenderToOtherState")))
            yield return "No completion time is reported";
    }
}

public static class WarNegotiations
{
    internal const string ProposeToSurrenderGloss =
        "(loser-side voluntary surrender only; normal when winning — use surrender_terms(op=\"force\") once enemy War Support reaches 0)";

    private static bool HasFlagToken(string? failureFlags, string token) =>
        !string.IsNullOrWhiteSpace(failureFlags) &&
        failureFlags.Split(new[] { ',', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(f => string.Equals(f, token, StringComparison.OrdinalIgnoreCase));

    public static string FormatLockedActionGloss(string? actionType, string? failureFlags)
    {
        if (string.Equals(actionType?.Trim(), "ProposeToSurrender", StringComparison.OrdinalIgnoreCase) &&
            HasFlagToken(failureFlags, "WrongSurrenderToOtherState"))
        {
            return " " + ProposeToSurrenderGloss;
        }
        return string.Empty;
    }
}
