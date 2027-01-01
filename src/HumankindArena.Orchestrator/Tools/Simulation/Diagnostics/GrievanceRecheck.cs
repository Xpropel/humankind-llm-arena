using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Both exact refusals precede order construction. Keep the original result and
    // use only the existing player refresh to choose a read-only destination.
    internal static string GrievanceRecheck(GameActionCommandDto cmd, GameActionResultDto ticket,
        EmpireCompleteHumanView input, ToolSessionContext context, LlmToolCall call, LiveFailureRefresh? observed)
    {
        if (call?.Name != "grievance" || string.IsNullOrWhiteSpace(call.Id) || cmd == null || cmd.ActionId != call.Id ||
            ticket == null || ticket.ActionId != cmd.ActionId || ticket.ActionType != cmd.ActionType || ticket.Succeeded ||
            ticket.OrderResponse != "BridgeRejected" || ticket.OrderType != "" || ticket.IsTimeout ||
            ticket.OutcomeKind != OrderOutcomeKind.Failed || ticket.PostOrderResponse != null ||
            ticket.PostOrderResponseValue != null || ticket.ValidationStatus != null || ticket.ValidationFrame != null ||
            ticket.ValidationReadings != null || ticket.EngineFailureFlags != null || ticket.FailureCode != null ||
            ticket.VerificationMessage != null || ticket.PathResultStatus != null || ticket.EngagementReceipt != null ||
            ticket.SubmittedTargetTile != null || ticket.SubmittedTargetKind != null || ticket.SubmittedVisibleSettlement != null ||
            ticket.ObservedEndRound != null || ticket.ObservedEndDeployment != null || ticket.ObservedTargetDeath != null ||
            ticket.ObservedTargetImpact != null || ticket.ObservedBattleMove != null || ticket.ObservedWallBreach != null ||
            ticket.ObservedPingAcknowledgement != null || ticket.ObservedAirReport != null || ticket.ObservedBuyout != null ||
            ticket.ObservedDisband != null || ticket.ObservedLicenseChange != null ||
            context.InputClosed || input?.Meta is not { IsAlive: true, IsReady: false, EmpireIndex: >= 0 } start ||
            start.EmpireIndex != context.EmpireIndex || start.Turn != context.Turn ||
            !PlayerViewBoundary.SupportsLiveOrders(start.BridgeVersion) || cmd.Parameters is not { } p ||
            !int.TryParse(p.GetValueOrDefault("otherEmpireIndex"), NumberStyles.None, CultureInfo.InvariantCulture, out int peer) ||
            !DiplomaticViewerRules.CanReadGrievancePartner(input, peer))
            return "";

        bool matched = cmd.ActionType switch
        {
            "grievance_action_batch" => ticket.Message == "Review the complete current list of your grievances with this empire." &&
                GrievanceBatch.Checked(input, p) != null,
            "grievance_action" => ticket.Message == "Refresh your bilateral grievance and select an active action." &&
                p.Count == 3 && p.GetValueOrDefault("action") is (GrievanceBatch.Demand or GrievanceBatch.Renounce) &&
                ValidateAgainstLiveState(cmd, input) == null,
            _ => false
        };
        if (!matched || !SameGrievanceSelection(call.ArgumentsJson, p, cmd.ActionType == "grievance_action_batch"))
            return "";

        bool detail = !context.LastRefreshFailed &&
            observed is { EarlyError: null, ErrorCode: null, EchoSuffix: null, View: { Meta: { } end } after } &&
            PlayerViewBoundary.SameFrameScope(input, after) && start.EmpireGuid > 0 && end.EmpireGuid == start.EmpireGuid &&
            start.BridgeVersion == end.BridgeVersion && start.NumberOfMajorEmpires == end.NumberOfMajorEmpires &&
            start.SandboxFrame <= end.SandboxFrame && start.SeatObservationSequence > 0 &&
            end.SeatObservationSequence > start.SeatObservationSequence && start.CapturedAtUtc != default &&
            start.CapturedAtUtc.Offset == TimeSpan.Zero && end.CapturedAtUtc.Offset == TimeSpan.Zero &&
            start.CapturedAtUtc < end.CapturedAtUtc && DiplomaticTargets.Current(input) &&
            DiplomaticTargets.CanSuggest(input, peer) && DiplomaticTargets.CanSuggest(after, peer);
        return detail
            ? FormattableString.Invariant($" No native order sent. Refresh view_panel(tab=\"diplomacy\",targetId=\"{peer}\").")
            : " No native order sent. Refresh view_panel(tab=\"diplomacy\").";
    }

    private static bool SameGrievanceSelection(string json, Dictionary<string, string> p, bool batch)
    {
        if (string.IsNullOrEmpty(json)) return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var args = doc.RootElement;
            string action = p["action"] == GrievanceBatch.Demand ? "demand" : "renounce";
            if (args.ValueKind != JsonValueKind.Object || args.EnumerateObject().Count() != 3 ||
                !args.TryGetProperty("empireId", out var empire) || empire.ValueKind != JsonValueKind.Number ||
                empire.GetRawText() != p["otherEmpireIndex"] ||
                !args.TryGetProperty("action", out var op) || op.ValueKind != JsonValueKind.String ||
                !op.ValueEquals(batch ? action + "_all" : action))
                return false;
            return batch
                ? args.TryGetProperty("grievanceIds", out var ids) && ids.ValueKind == JsonValueKind.String &&
                    ids.ValueEquals(p["grievanceIndices"])
                : args.TryGetProperty("grievanceId", out var id) && id.ValueKind == JsonValueKind.Number &&
                    id.GetRawText() == p["grievanceIndex"];
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            Console.Error.WriteLine("[Diplomacy] Grievance selection unavailable. No player-specific hint issued.");
            return false;
        }
    }
}
