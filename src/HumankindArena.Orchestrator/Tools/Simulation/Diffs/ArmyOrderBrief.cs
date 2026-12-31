using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Only for the two first-line summaries. Keep the original tool slot, receipt and order verdict.
    internal static string? ArmyOrderBrief(LlmToolCall call, EmpireCompleteHumanView? input,
        ToolProcessOutcome result, ToolSessionContext ctx, int round) =>
        ArmyOrderSummaries(call, input, result, ctx, round, null, out _);

    internal static string? ArmyOrderSummaries(LlmToolCall call, EmpireCompleteHumanView? input,
        ToolProcessOutcome result, ToolSessionContext ctx, int round, string? delivered, out string? routeHistory)
    {
        routeHistory = null;
        if (call.Name is not ("found_outpost" or "army_transfer") || string.IsNullOrWhiteSpace(call.Id) ||
            round < 1 || round != ctx.CurrentRoundIndex || ctx.ReplyOnlyGuidance || ctx.AfterReady ||
            ctx.InputClosed || ctx.LastRefreshFailed || !ctx.NeedsFreshViewBeforeNextMutation ||
            input?.Meta is not { IsAlive: true, IsReady: false, WorldSeed: null, EmpireGuid: > 0,
                WorldWidth: > 0, WorldHeight: > 0, SeatObservationSequence: > 0 } a ||
            result is not { Succeeded: false, March: null, SeaForecast: null, Route: null, Range: null,
                UpdatedView: { Meta: { IsAlive: true, IsReady: false, WorldSeed: null } b } after,
                AuditedActions: [{ Cmd: { Parameters: {} p } cmd, Res: {
                    IsTimeout: false, FailureCode: null, SubmittedTargetKind: null, SubmittedTargetTile: null,
                    SubmittedVisibleSettlement: null, EngagementReceipt: null, ObservedBuyout: null,
                    ObservedDisband: null, ObservedLicenseChange: null, ObservedPingAcknowledgement: null,
                    ObservedEndRound: null, ObservedEndDeployment: null, ObservedTargetDeath: null,
                    ObservedTargetImpact: null, ObservedBattleMove: null, ObservedWallBreach: null,
                    ObservedAirReport: null } ticket }] } ||
            cmd.ActionId != call.Id || ticket.ActionId != call.Id || ticket.ActionType != cmd.ActionType ||
            a.BridgeVersion != ArenaRelease.Current || b.BridgeVersion != a.BridgeVersion ||
            !IdentifiedObservation(input) || !PlayerViewBoundary.SameFrameScope(input, after) ||
            a.EmpireIndex != ctx.EmpireIndex || a.Turn < 1 || a.Turn != ctx.Turn || b.EmpireGuid != a.EmpireGuid ||
            a.NumberOfMajorEmpires != b.NumberOfMajorEmpires || a.EmpireIndex >= a.NumberOfMajorEmpires ||
            a.CapturedAtUtc == default || a.CapturedAtUtc.Offset != TimeSpan.Zero || b.CapturedAtUtc.Offset != TimeSpan.Zero ||
            b.CapturedAtUtc <= a.CapturedAtUtc || !(b.SeatObservationSequence > a.SeatObservationSequence) ||
            a.ObservationSequence is <= 0 || a.ObservationSequence.HasValue != b.ObservationSequence.HasValue ||
            b.ObservationSequence <= a.ObservationSequence || input.UnavailableSections is not { Count: 0 } ||
            after.UnavailableSections is not { Count: 0 }) return null;

        try
        {
            var inv = CultureInfo.InvariantCulture;
            if (!ulong.TryParse(p.GetValueOrDefault("armyGuid"), NumberStyles.None, inv, out var id) ||
                id == 0 || p["armyGuid"] != id.ToString(inv) ||
                !int.TryParse(p.GetValueOrDefault("tileIndex"), NumberStyles.None, inv, out int tile) ||
                p["tileIndex"] != tile.ToString(inv) || tile >= (long)a.WorldWidth * a.WorldHeight ||
                result.TargetKey != (call.Name == "found_outpost" ? "found_outpost:" : "") + p["armyGuid"] ||
                !ExactBriefSelection(call, cmd, tile % a.WorldWidth, tile / a.WorldWidth) ||
                BriefBody(result) is not {} body) return null;

            // The prompt clips the whole line, including the key already owned by the rejection ledger.
            int budget = 180 - $"[{result.ErrorCode} @ {call.Name}({result.TargetKey})] ".Length;
            string? Fit(params string[] options) => options.FirstOrDefault(s => s.Length <= budget);
            string site = FormattableString.Invariant($"({tile % a.WorldWidth},{tile / a.WorldWidth})");
            string stamp = FormattableString.Invariant($"F{b.SandboxFrame}");
            if (call.Name == "army_transfer")
            {
                if (result.ErrorCode != "Invalid" || OrderAudit.Kind(ticket) != OrderAudit.Rejected ||
                    SplitEdgeRead.VerifiedReceipt(ctx, input, call.Id, cmd, ticket, after, body) is not {} edge) return null;
                string member = edge.Member.ToString(inv);
                string gap = Math.Abs((long)edge.StartHeight - edge.EndHeight).ToString(inv);
                return Fit($"Split rejected. {stamp} unit {member} to {site}. Height gap {gap}. Stoppable does not prove passage. Cause unknown. Check army_cursor_preview if offered.",
                    $"Split rejected. {stamp} unit {member} to {site}. Height gap {gap}. Cause unknown. Check army_cursor_preview if offered.",
                    $"Split rejected. {stamp} unit {member} to {site}. Cause unknown. Check army_cursor_preview if offered.",
                    $"Split rejected. {stamp} unit {member} to {site}. Cause unknown. Recheck first.");
            }

            if (result.ErrorCode != OrderAudit.Pending || OrderAudit.Kind(ticket) != OrderAudit.Pending ||
                ticket is not { OutcomeKind: OrderOutcomeKind.PendingOrUnverified, EngineFailureFlags: null,
                    ValidationReadings: null, ValidationFrame: null, ValidationStatus: null,
                    VerificationMessage: { Length: > 0 and <= 16384 } vm } ||
                body != "WARNING [PendingOrUnverified] " + vm ||
                FieldIdentity.Army(input, id) is not {} first || FieldIdentity.Army(after, id) is not {} last) return null;

            // Require the exact receipt for this selection, including all independent battle notices.
            // Only the founder's verified viewer slot can supply a battle number.
            bool remembered = p.ContainsKey(SettlementCursorBinding.Evidence);
            // Only the previous-turn reminder has a 180-character cap including its scope.
            // Never replace the audit excerpt or discard a co-issued alert.
            if (remembered && vm.StartsWith($"[{RouteCommittedInTransitTag}] ", StringComparison.Ordinal))
            {
                if (delivered == result.Feedback && result.ReadAlert == null && result.TurnAlert == null &&
                    PastCampRoute(cmd, ticket, input, after, first, last, tile, vm))
                {
                    string when = FormattableString.Invariant($"T{a.Turn} F{b.SandboxFrame}");
                    routeHistory = Fit(
                        $"{when} army {p["armyGuid"]} had an active route to {site}. Founding was unconfirmed. Recheck the army before reissuing.",
                        $"Army {p["armyGuid"]} had GoTo {site}. Founding was unconfirmed. Recheck army first.");
                }
                return null;
            }
            var battle = remembered ? null : FoundingBattleNotice(cmd, ticket, input, after, first, tile);
            var detail = remembered
                ? RememberedApproach(cmd, ticket, input, after, id, tile)
                : battle ?? CampStride(cmd, ticket, input, after);
            if (detail == null || detail + FormatNewlySpawnedActiveBattlesAlert(input, after, cmd.ActionType) != vm ||
                TerritoryEvidence(cmd.ActionType, cmd, ticket, input, after) is not {} read ||
                read.Outcome != OrderOutcomeKind.PendingOrUnverified || read.Feedback != detail) return null;

            if (battle != null)
            {
                if (last.ViewerBattleSlot is not int slot) return null;
                string number = after.Military.ActiveBattles[slot].BattleGuid.ToString(inv);
                return Fit($"Order accepted. {stamp} army {id} at {site} in battle {number}. Outpost unconfirmed. Do not resend. Recheck after combat.",
                    $"Order accepted. {stamp} at {site} in battle {number}. Outpost unconfirmed. Do not resend.",
                    $"Order accepted. At target in battle {number}. Outpost unconfirmed. Do not resend.");
            }
            string start = FormattableString.Invariant($"F{a.SandboxFrame} ({first.Column},{first.Row})");
            string stop = FormattableString.Invariant($"{stamp} ({last.Column},{last.Row})");
            // A missing destination after movement does not prove cancellation or arrival.
            if (remembered)
                return Fit($"Accepted. {start} -> {stop}. Prior goal {site} no longer listed. Outpost unconfirmed. Recheck first.",
                    $"Order accepted. {stop}. Goal {site} no longer listed. Outpost unconfirmed. Recheck first.",
                    $"Order accepted. Prior goal no longer listed. Outpost unconfirmed. Recheck first.");
            return Fit($"Order accepted. Army {id} {start} -> {stop}. No GoTo shown. Outpost {site} unconfirmed. Recheck army and site first.",
                $"Order accepted. {start} -> {stop}. No GoTo shown. Outpost {site} unconfirmed. Recheck first.",
                $"Order accepted. {stop}. No GoTo shown. Outpost {site} unconfirmed. Recheck first.");
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            System.Diagnostics.Trace.TraceWarning("Kept the original army order summary ({0}).", ex.GetType().Name);
            return null;
        }
    }

    // Use the submitted coordinate and the owner's two rosters only. Neither a route nor
    // its estimate establishes arrival, a charge, an active route today or an outpost.
    private static bool PastCampRoute(GameActionCommandDto cmd, GameActionResultDto ticket,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after,
        ArmyCompleteState first, ArmyCompleteState last, int tile, string vm)
    {
        var a = before.Meta;
        var p = cmd.Parameters;
        if (ticket.PathResultStatus != null || !ConsistentNativeResult(ticket) ||
            !BoundNativeChange(cmd, ticket, "OrderGoToAndSettle", before, after) ||
            !MovementCellsMatch(a, after.Meta, first, last, tile) || first.TileIndex == tile || last.TileIndex == tile ||
            first.OwnCondition is not { OwnRosterVerified: true, HasGoToAction: false, CanFurtherGoToAction: not true } ||
            first.GoToDestinationTileIndex != null || first.GoToDestinationTurn != null ||
            last.OwnCondition is not { OwnRosterVerified: true, HasGoToAction: true } ||
            last.GoToDestinationTileIndex != tile ||
            SettlementCursorBinding.Read(p, a.EmpireIndex, a.GameId, a.LoadId, a.Turn) is not {} source ||
            source.FromFrame != a.SandboxFrame || source.Tile != first.TileIndex || source.Formation != first.ArmyGuid ||
            p["fromFrame"] != source.FromFrame.ToString(CultureInfo.InvariantCulture) ||
            p["expectedOrigin"] != source.Tile.ToString(CultureInfo.InvariantCulture) ||
            p["observedRoster"] != string.Join(",", source.Units) ||
            !SettlementCursorBinding.Bound(before, p) || source.Units.Length != first.UnitsTotalCount ||
            FormationRoster.Select(after, false, first.ArmyGuid) is not {} end ||
            end.Units.Length != last.UnitsTotalCount || !source.Units.SequenceEqual(end.Units)) return false;
        foreach (var v in new[] { before, after })
        {
            var own = v.Military.OwnArmies;
            if (own.Count != v.Military.OwnArmyCount || own.Count != v.Military.OwnArmiesTotalCount ||
                own.Any(x => x == null || x.OwnerEmpireIndex != a.EmpireIndex ||
                    x.ArmyGuid != first.ArmyGuid && (x.Units == null ||
                        x.Units.Any(u => u?.UnitGuid is not ulong key || source.Units.Contains(key)))) ||
                v.Military.OwnSquadrons?.Any(s => s?.Units == null || s.SquadronGuid == first.ArmyGuid ||
                    s.Units.Any(u => u?.UnitGuid is not ulong key || source.Units.Contains(key))) != false ||
                v.Settlements?.Any(s => s == null || s.TileIndex == tile) != false) return false;
        }
        // This reconstructs only the verified pending detail. Any other text, including
        // an independent battle notification in the verification message, keeps its original place.
        return IsVerifiedInTransitGoToAndSettle(cmd, ticket, before, after) &&
            TerritoryEvidence(cmd.ActionType, cmd, ticket, before, after) is {} read &&
            read.Outcome == OrderOutcomeKind.PendingOrUnverified && read.Feedback == vm &&
            string.IsNullOrEmpty(FormatNewlySpawnedActiveBattlesAlert(before, after, cmd.ActionType));
    }

    private static bool ExactBriefSelection(LlmToolCall call, GameActionCommandDto cmd, int x, int y)
    {
        if (call.ArgumentsJson is not { Length: > 0 and <= 8192 } json || json.Contains('\\')) return false;
        using var doc = JsonDocument.Parse(json);
        var args = doc.RootElement;
        var p = cmd.Parameters;
        var inv = CultureInfo.InvariantCulture;
        bool Text(string key, string expected) => args.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.String && value.GetString() == expected;
        bool Number(string key, int expected) => args.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.Number && value.GetRawText() == expected.ToString(inv);
        if (args.ValueKind != JsonValueKind.Object || !Text("armyId", p["armyGuid"]) ||
            !Number("x", x) || !Number("y", y)) return false;
        if (call.Name == "army_transfer")
            return cmd.ActionType == "split_army" && args.EnumerateObject().Count() == 5 &&
                Text("op", "split") && p.TryGetValue("unitGuids", out var unit) && Text("units", unit);
        // Only the host can add the four cursor fields. RememberedApproach
        // independently binds them to the original seat, roster and frame.
        bool selection = p.Count == 4 && p.Keys.All(k => k is "armyGuid" or "tileIndex" or "maxTurns" or "convertIntoCity") ||
            p.Count == 8 && p.ContainsKey(SettlementCursorBinding.Evidence);
        return cmd.ActionType == "goto_and_settle" && selection &&
            p["convertIntoCity"] == "false" && args.EnumerateObject().Count() == 6 && Text("mode", "move") &&
            args.TryGetProperty("convertIntoCity", out var city) && city.ValueKind == JsonValueKind.False &&
            int.TryParse(p["maxTurns"], NumberStyles.None, inv, out int n) && n > 0 &&
            p["maxTurns"] == n.ToString(inv) && Number("maxTurns", n);
    }

    private static string? BriefBody(ToolProcessOutcome result)
    {
        if (result.Feedback is not { Length: > 0 and <= 32768 } text) return null;
        int start = result.ReadAlert?.Chars ?? 0, tail = result.TurnAlert?.Chars ?? 0;
        if (start is < 0 or > 8192 || tail is < 0 or > 8192 || start + tail >= text.Length) return null;
        static bool Notice(string part, bool first, ReadAlertBoundary bound) =>
            ToolDeliveryProof.NoticePart(part, first) && ReadAlertBoundary.From(part) == bound &&
            !part.Contains("WARNING [", StringComparison.OrdinalIgnoreCase) &&
            !part.Contains("Order accepted.", StringComparison.OrdinalIgnoreCase) &&
            !part.Contains("No GoTo shown.", StringComparison.OrdinalIgnoreCase);
        if (result.ReadAlert is {} head && !Notice(text[..start], true, head) ||
            result.TurnAlert is {} end && !Notice(text[^tail..], false, end)) return null;
        return text[start..^tail];
    }
}
