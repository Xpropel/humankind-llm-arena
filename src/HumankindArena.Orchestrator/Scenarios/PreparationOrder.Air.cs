using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal sealed partial class PreparationOrder
{
    internal sealed record AirStep(string Op, ulong Squadron, ulong[] Units, int X, int Y, bool? Enabled, ulong TargetSquadron)
    {
        internal bool IsStrike => Op is "air_strike" or "missile_strike" or "nuclear_strike";
        internal bool IsPatrol => Op == "patrol";
    }

    internal AirStep? ReadAirStep()
    {
        if (Tool != "air_command") return null;
        string op = Args.GetValueOrDefault("op") ?? "";
        if (!ulong.TryParse(Args.GetValueOrDefault("squadronId"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
            id == 0 || id.ToString(CultureInfo.InvariantCulture) != Args["squadronId"])
            return null;

        bool Exact(params string[] keys) => keys.Length == Args.Count && keys.All(Args.ContainsKey);
        bool CanonicalUnits(out ulong[] ids)
        {
            ids = Array.Empty<ulong>();
            return Args.TryGetValue("units", out var raw) &&
                   FieldIdentity.TryUnits(raw, out ids) &&
                   string.Join(",", ids.Select(u => u.ToString(CultureInfo.InvariantCulture))) == raw;
        }
        bool CanonicalCoord(string key, out int value)
        {
            value = -1;
            return Args.TryGetValue(key, out var raw) &&
                   int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out value) &&
                   value >= 0 &&
                   value.ToString(CultureInfo.InvariantCulture) == raw;
        }
        bool CanonicalId(string key, out ulong value)
        {
            value = 0;
            return Args.TryGetValue(key, out var raw) &&
                   ulong.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out value) &&
                   value != 0 &&
                   value.ToString(CultureInfo.InvariantCulture) == raw;
        }

        switch (op)
        {
            case "patrol":
                if (!Exact("op", "squadronId", "units", "enabled") ||
                    !CanonicalUnits(out var patrolUnits) ||
                    Args["enabled"] is not ("true" or "false"))
                    return null;
                return new(op, id, patrolUnits, -1, -1, Args["enabled"] == "true", 0);

            case "fly_to":
                if (!Exact("op", "squadronId", "x", "y") ||
                    !CanonicalCoord("x", out int fx) || !CanonicalCoord("y", out int fy))
                    return null;
                return new(op, id, Array.Empty<ulong>(), fx, fy, null, 0);

            case "split":
                if (!Exact("op", "squadronId", "units", "x", "y") ||
                    !CanonicalUnits(out var splitUnits) ||
                    !CanonicalCoord("x", out int sx) || !CanonicalCoord("y", out int sy))
                    return null;
                return new(op, id, splitUnits, sx, sy, null, 0);

            case "merge":
                if (!Exact("op", "squadronId", "units", "targetSquadronId", "x", "y") ||
                    !CanonicalUnits(out var mergeUnits) ||
                    !CanonicalId("targetSquadronId", out var targetSq) || targetSq == id ||
                    !CanonicalCoord("x", out int mx) || !CanonicalCoord("y", out int my))
                    return null;
                return new(op, id, mergeUnits, mx, my, null, targetSq);

            case "air_strike":
                if (!Exact("op", "squadronId", "units", "x", "y") ||
                    !CanonicalUnits(out var strikeUnits) ||
                    !CanonicalCoord("x", out int ax) || !CanonicalCoord("y", out int ay))
                    return null;
                return new(op, id, strikeUnits, ax, ay, null, 0);

            case "missile_strike":
            case "nuclear_strike":
                if (!Exact("op", "squadronId", "units", "x", "y") ||
                    !CanonicalUnits(out var singleUnit) || singleUnit.Length != 1 ||
                    !CanonicalCoord("x", out int tx) || !CanonicalCoord("y", out int ty))
                    return null;
                return new(op, id, singleUnit, tx, ty, null, 0);

            case "disband":
                if (!Exact("op", "squadronId", "units") ||
                    !CanonicalUnits(out var disbandUnits))
                    return null;
                return new(op, id, disbandUnits, -1, -1, null, 0);

            default:
                return null;
        }
    }

    internal static void ValidateAirSteps(ScenarioPlan plan)
    {
        var state = new Dictionary<(int Seat, ulong Squadron), (bool HasPatrolDisable, bool HasMainOp)>();
        foreach (var s in plan.AtHandoff.Where(s => s.Tool == "air_command"))
        {
            if (string.IsNullOrWhiteSpace(plan.SourceFile) || string.IsNullOrWhiteSpace(plan.SourceSha256) ||
                plan.NewGame != null || s.ReadAirStep() is not { } step)
                throw new InvalidDataException("Use a hash-checked save copy and one explicit mission per selected squadron.");

            var key = (s.Seat, step.Squadron);
            var cur = state.GetValueOrDefault(key);
            if (step.IsPatrol)
            {
                if (cur.HasPatrolDisable || cur.HasMainOp)
                    throw new InvalidDataException("Use a hash-checked save copy and one explicit mission per selected squadron.");
                // patrol=false may precede a single subsequent mission (e.g. air_strike) on the same squadron;
                // patrol=true is terminal for this squadron in AtHandoff.
                state[key] = step.Enabled == false ? (true, false) : (true, true);
            }
            else
            {
                if (cur.HasMainOp)
                    throw new InvalidDataException("Use a hash-checked save copy and one explicit mission per selected squadron.");
                state[key] = (cur.HasPatrolDisable, true);
            }
        }
    }

    internal StrikeSelection? AirPreview(EmpireCompleteHumanView v)
    {
        if (ReadAirStep() is not { IsStrike: true } s || v.Meta.EmpireIndex != Seat || !v.Meta.IsAlive ||
            v.UnavailableSections?.Count != 0 || Turn != -1 && Turn != v.Meta.Turn ||
            s.X >= v.Meta.WorldWidth || s.Y >= v.Meta.WorldHeight ||
            (long)s.Y * v.Meta.WorldWidth + s.X > int.MaxValue ||
            FieldIdentity.Squadron(v, s.Squadron) is not
            {
                OwnRosterVerified: true, IsLockedByBattle: false,
                IsLockedByAirStrike: false, SquadronState: "Idle"
            } squad ||
            FormationRoster.Select(v, true, s.Squadron) == null ||
            s.Units.Any(id => squad.Units.Count(u => u.UnitGuid == id && u.Operations?.FlightState == "Idle") != 1))
            return null;
        int tile = s.Y * v.Meta.WorldWidth + s.X;
        if (FieldIdentity.Visible(v, tile) == null || v.Map.ExploredHexTiles.Count(t => t.TileIndex == tile) != 1 ||
            !FieldOperationRules.VisibleForeignEntity(v, tile) || StrikePreviewRules.ObservedArena(v, tile))
            return null;
        return StrikePreviewRules.Select(v, Args["op"], s.Squadron, s.Units, tile);
    }

    internal bool AirApproved(EmpireCompleteHumanView before, EmpireCompleteHumanView current,
        StrikeSelection q, StrikeAnswer? answer)
    {
        if (!PlayerViewBoundary.SameFrameScope(before, current) || before.Meta.BridgeVersion != current.Meta.BridgeVersion ||
            !StrikePreviewRules.Same(q, AirPreview(before)) || !StrikePreviewRules.Same(q, AirPreview(current)) ||
            !StrikePreviewRules.Safe(before, q, answer) || answer?.SandboxFrame > current.Meta.SandboxFrame ||
            answer?.Preview is not { IsValid: true, FailureFlags: "None" } preview ||
            preview.AttackerInvolvedUnitCount != q.Units.Length || preview.TargetingABattle == true ||
            FormationRoster.Select(before, true, q.Parent)?.Matches(current) != true ||
            FieldIdentity.Visible(before, q.Tile) is not { } a || FieldIdentity.Visible(current, q.Tile) is not { } b ||
            a.VisibleDistrictGuid != b.VisibleDistrictGuid || a.VisibleArmyGuid != b.VisibleArmyGuid ||
            a.VisibleSquadronGuid != b.VisibleSquadronGuid || a.TerritoryIndex != b.TerritoryIndex ||
            a.DistrictName != b.DistrictName)
            return false;
        // A controlled preparation never starts a new conflict or acts on a bare position.
        bool War(EmpireCompleteHumanView v, int owner) => owner >= 0 && owner != Seat &&
            v.Diplomacy.MajorRelations.Count(r => r.OtherEmpireIndex == owner && r.IsAtWar == true) == 1;
        return preview.Results.Any(r => r.TileIndex == q.Tile &&
            (r.TargetEntityType == "Army" || r.TargetEntityType == "District" && b.VisibleDistrictGuid is > 0)) &&
            preview.Results.All(r => War(before, r.EmpireIndex) && War(current, r.EmpireIndex) &&
                StrikePreviewRules.MatchesTarget(current, q, r));
    }

    private async Task<EmpireCompleteHumanView> ReviewAirAsync(BridgeApiClient bridge, EmpireCompleteHumanView view, CancellationToken ct)
    {
        var step = ReadAirStep() ?? throw new InvalidDataException("Invalid air preparation order. No order sent.");
        if (step.IsStrike)
        {
            var request = AirPreview(view) ?? throw new InvalidDataException(
                "Select idle aircraft from one own squadron and a visible occupied target. No order sent.");
            var response = await bridge.TryStrikePreviewAsync(request, ct);
            var current = await bridge.GetEmpireHumanViewAsync(Seat, true, true, ct);
            if (current == null || !AirApproved(view, current, request, response))
                throw new InvalidDataException("No verified native preview for this selection against a current opponent. No order sent.");
            return current;
        }

        if (view.Meta.EmpireIndex != Seat || !view.Meta.IsAlive || view.UnavailableSections?.Count != 0 ||
            (Turn != -1 && Turn != view.Meta.Turn) ||
            FieldIdentity.Squadron(view, step.Squadron) is not { OwnRosterVerified: true })
            throw new InvalidDataException("Selected own squadron is unavailable for this air step. No order sent.");
        if (step.X >= 0 && step.Y >= 0)
        {
            if (step.X >= view.Meta.WorldWidth || step.Y >= view.Meta.WorldHeight ||
                (long)step.Y * view.Meta.WorldWidth + step.X > int.MaxValue ||
                FieldIdentity.Visible(view, step.Y * view.Meta.WorldWidth + step.X) == null)
                throw new InvalidDataException("Selected air destination tile is out of bounds or not visible. No order sent.");
        }
        var (err, cmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("review-air", Tool, Args, view);
        if (err != null || cmd == null || FieldOperationRules.Check(view, cmd.ActionType, cmd.Parameters) != null)
            throw new InvalidDataException("Selected air operation failed live preflight checks. No order sent.");
        return view;
    }

    internal bool SameAirMission(EmpireCompleteHumanView before, string callId, ToolProcessOutcome result)
    {
        if (!result.Succeeded || result.AuditedActions.Count != 1 || string.IsNullOrEmpty(callId) ||
            ReadAirStep() is not { } step)
            return false;
        var (cmd, ticket) = result.AuditedActions[0];
        if (cmd.ActionId != callId || ticket.OutcomeKind != OrderOutcomeKind.Applied)
            return false;

        if (step.Op == "air_strike")
        {
            if (AirPreview(before) is not { } q) return false;
            var expected = StrikePreviewRules.Parameters(q.Operation, q.Parent, q.Units, q.Tile);
            if (expected.Count != cmd.Parameters.Count ||
                !expected.All(kv => cmd.Parameters.GetValueOrDefault(kv.Key) == kv.Value))
                return false;
            return ticket.ObservedAirReport != null &&
                   SimulationOrderToolHandler.MatchesAirReceipt(before, result.UpdatedView, cmd, ticket, ticket.ObservedAirReport);
        }

        if (step.IsStrike)
        {
            if (AirPreview(before) is not { } q) return false;
            var expected = StrikePreviewRules.Parameters(q.Operation, q.Parent, q.Units, q.Tile);
            if (expected.Count != cmd.Parameters.Count ||
                !expected.All(kv => cmd.Parameters.GetValueOrDefault(kv.Key) == kv.Value))
                return false;
            return SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, result.UpdatedView).Outcome == OrderOutcomeKind.Applied;
        }

        string expectedAction = step.Op switch
        {
            "patrol" => "toggle_squadron_patrol",
            "fly_to" => "fly_squadron",
            "split" => "split_squadron",
            "merge" => "merge_squadron",
            "disband" => "disband_air_units",
            _ => ""
        };
        if (string.IsNullOrEmpty(expectedAction) || cmd.ActionType != expectedAction ||
            cmd.Parameters.GetValueOrDefault("squadronGuid") != step.Squadron.ToString(CultureInfo.InvariantCulture))
            return false;
        return SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, result.UpdatedView).Outcome == OrderOutcomeKind.Applied;
    }
}
