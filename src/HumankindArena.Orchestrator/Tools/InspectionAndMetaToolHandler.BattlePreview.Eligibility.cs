using System.Globalization;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    // SR-20 (D12): render independent direct-engagement and approach-route blocks whenever
    // the bridge populated the split status fields, without leaking fogged steps or breaking
    // legacy BattleApproachFeedback / Approach11 string pins.
    internal static string FormatSplitPreviewBlocks(BattlePreviewRequestDto? request, BattlePreviewDto preview) =>
        FormatSplitPreviewBlocks(request, preview, null, null);

    internal static string FormatSplitPreviewBlocks(
        BattlePreviewRequestDto? request, BattlePreviewDto preview, EmpireCompleteHumanView? view, ArmyCompleteState? attacker,
        bool restrictedHint = false)
    {
        if (string.IsNullOrEmpty(preview.DirectPreviewStatus) && string.IsNullOrEmpty(preview.ApproachPreviewStatus))
            return string.Empty;
        string directStatus = string.IsNullOrEmpty(preview.DirectPreviewStatus) ? "Unknown" : preview.DirectPreviewStatus;
        string approachStatus = string.IsNullOrEmpty(preview.ApproachPreviewStatus)
            ? (request?.Approach != null ? "Unknown" : "Omitted")
            : preview.ApproachPreviewStatus;
        bool nativeDirectFailed = preview.DirectOrderAllowed == false || preview.BattleCreationAllowed == false;
        var sb = new StringBuilder();
        sb.AppendLine();
        bool separate=RoutedMatchup.Separate(preview);
        sb.Append("[DirectEngagementPreview] Status=").Append(separate?"NotChecked":directStatus);
        if (!separate && preview.DirectEngineValid.HasValue)
            sb.Append(" DirectEngineValid=").Append(preview.DirectEngineValid.Value);
        if (!separate && preview.DirectIsFinished.HasValue)
            sb.Append(" DirectIsFinished=").Append(preview.DirectIsFinished.Value);
        if (separate)
            sb.Append(" at the army's current position. No order sent.");
        else if (!restrictedHint && !string.IsNullOrWhiteSpace(preview.DirectPreviewMessage))
            sb.Append(" — ").Append(preview.DirectPreviewMessage);
        else
            sb.Append(" (read-only; no order sent).");
        if (nativeDirectFailed)
            sb.Append(" (matchup preview only — native ValidateOrderCreateBattle/ValidateBattleCreation FAILED; do NOT treat Previewable=true as DirectOrderValid=true!)");
        sb.AppendLine();
        sb.Append("[ApproachRoutePreview] Status=").Append(approachStatus);
        if (preview.EffectiveApproach?.MaxTurns is int maxTurns && maxTurns > 0)
            sb.Append(" maxTurns=").Append(maxTurns.ToString(CultureInfo.InvariantCulture));
        if (approachStatus is "NotVisible" or "UnderFog" or "Unavailable" or "Stale" or "Busy")
            sb.Append(" — EntireRouteVisible preserved; no fog path revealed.");
        else if (approachStatus == "Omitted")
            sb.Append(" — no route fields supplied; direct engagement preview only.");
        else if (!restrictedHint && !string.IsNullOrWhiteSpace(preview.ApproachFailureMessage))
            sb.Append(" — ").Append(preview.ApproachFailureMessage).Append(" EntireRouteVisible preserved; no fog path revealed.");
        else
            sb.Append(" — EntireRouteVisible preserved; no fog path revealed.");
        sb.Append(RoutedMatchup.Caption(preview));
        sb.Append(FormatBattleCreationEligibilitySplit(preview, view, attacker));
        return sb.ToString();
    }

    // SR-23r2 (E26) + SR-25 (SR24-A FB#1/#2): Explicit 5-field split separating visibility, previewability,
    // native direct-order validity (ValidateOrderCreateBattle/ValidateBattleCreation take precedence over
    // hypothetical RequestBattlePreview.IsValid!), goto-order validity, and viewer-safe public factors.
    internal static string FormatBattleCreationEligibilitySplit(
        BattlePreviewDto preview, EmpireCompleteHumanView? view = null, ArmyCompleteState? attacker = null)
    {
        string reason = preview.UnavailableReason ?? string.Empty;
        string frame = preview.ResultFrame.HasValue ? $"@F{preview.ResultFrame.Value}" : "@F?";
        string visible = reason is "NotVisible" or "UnderFog" ? $"false{frame}"
            : preview.EngineValid.HasValue || (preview.Succeeded && preview.DefenderGuid > 0UL) ? $"true{frame}"
            : $"unknown{frame}";
        string previewable = preview.Succeeded && preview.IsValid && preview.IsFinished == false ? "true"
            : preview.EngineValid == false ? "false"
            : "unknown";
        bool nativeDirectFailed = preview.DirectOrderAllowed == false || preview.BattleCreationAllowed == false;
        string directValid = nativeDirectFailed ? $"false{frame}"
            : RoutedMatchup.Separate(preview) ? $"unverified{frame}"
            : preview.DirectOrderAllowed == true && preview.BattleCreationAllowed != false ? $"true{frame}"
            // An invalid matchup can return before either order validator runs.
            : preview.DirectEngineValid == false || preview.EngineValid == false ? $"unverified{frame}"
            : preview.DirectPreviewStatus == "Confirmed" ? $"unverified{frame}"
            : $"unknown{frame}";
        string gotoValid=RoutedMatchup.GoTo(preview);
        bool silentBooleanRefusal = preview.Succeeded && !preview.IsValid && preview.EngineValid == false && preview.IsFinished == false;
        string publicReason;
        if (silentBooleanRefusal)
            publicReason = "none (boolean-only refusal; engine supplied no reason)";
        else if (nativeDirectFailed)
            publicReason = FormatNativeDirectFailureReason(preview, view, attacker);
        else
            publicReason = !string.IsNullOrWhiteSpace(reason) ? reason : "none";
        return $"\n[BattleCreationEligibility] Visible={visible} | Previewable={previewable} | DirectOrderValid={directValid} | GoToOrderValid={gotoValid} | PublicReason={publicReason}";
    }

    private static string FormatNativeDirectFailureReason(
        BattlePreviewDto preview, EmpireCompleteHumanView? view, ArmyCompleteState? attacker)
    {
        var factors = new List<string>(6);
        if (preview.AttackDiplomaticAbility == false)
            factors.Add("DiplomaticState(HasAttackDiplomaticAbility=false)");
        if (preview.AttackerIsAdjacent == false)
            factors.Add("NotAdjacent(AttackerIsAdjacent=false)");
        if (attacker != null && view != null && preview.ResultFrame == view.Meta.SandboxFrame)
        {
            if (EnginePanelInspector.RemainingMovement(attacker) == 0f)
                factors.Add("ZeroMP(0.0 remaining)");
            if (attacker.IsLocked == true)
                factors.Add("AttackerLocked(IsLocked=true)");
            if (EnginePanelInspector.IsArmyBusyWithActiveOvertimeAction(attacker, view))
                factors.Add($"AttackerBusy(State={attacker.State})");
            if (preview.DefenderKind == "Army" && preview.BattleTileIndex >= 0 &&
                FieldIdentity.Visible(view, attacker.TileIndex) is { } originHex &&
                FieldIdentity.Visible(view, preview.BattleTileIndex) is { } targetHex &&
                originHex.IsWater != targetHex.IsWater)
                factors.Add("WaterLandMismatch");
            if (preview.DefenderEmpireIndex >= 0 && view.Diplomacy?.MajorRelations != null &&
                view.Diplomacy.MajorRelations.FirstOrDefault(r => r != null && r.OtherEmpireIndex == preview.DefenderEmpireIndex) is { } rel &&
                !EnginePanelInspector.IsRelationAtWar(rel))
                factors.Add($"NotAtWar({rel.DiplomaticState})");
        }
        string header = $"ValidateOrderCreateBattle={preview.DirectOrderAllowed?.ToString() ?? "unknown"}/ValidateBattleCreation={preview.BattleCreationAllowed?.ToString() ?? "unknown"}";
        return factors.Count > 0
            ? $"{header} (visible factor(s): {string.Join(", ", factors)}; native validator returns boolean only)"
            : $"{header} (boolean-only refusal; engine supplied no sub-reason)";
    }
}
