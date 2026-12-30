using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    // =============================================================================================
    // Batch 2 (P0-B): battle_preview argument parsing + read-only result formatting.
    // battle_preview never dispatches a bridge order; every failure is reported, never fabricated.
    // =============================================================================================
    internal static string CurrentEngagement(EmpireCompleteHumanView view, ArmyCompleteState subject)
    {
        if (subject.OwnerEmpireIndex != view.Meta.EmpireIndex || subject.ArmyGuid == 0 ||
            !(subject.ViewerBattleSlot is int slot) || slot < 0 ||
            view.Military.ActiveBattles.Count <= slot) return "";
        var b = view.Military.ActiveBattles[slot];
        if (b == null || b.BattleGuid == 0 || b.IsFinished || b.ViewerBattleSlot != slot ||
            b.ViewerTurn?.EmpireIndex != view.Meta.EmpireIndex || !TacticalGuard.Participant(b, view.Meta.EmpireIndex)) return "";
        return $" This army is already in {b.BattleState}. Inspect the existing engagement with view_panel(tab=\"military\",targetId=\"battle:{b.BattleGuid}\").";
    }

    internal static (BattlePreviewRequestDto? Request, string? Error, string ErrorCode) BuildBattlePreviewRequest(
        Dictionary<string, string> args,
        EmpireCompleteHumanView view,
        ulong armyId)
    {
        (BattlePreviewRequestDto?, string, string) Refuse(string code, string message) =>
            (null, "ERROR [" + code + "] " + message, code);
        if (armyId == 0) return Refuse("InvalidArmy", "Choose one owned army.");
        if (args.ContainsKey("mode") || args.ContainsKey("useInstantResolve"))
            return Refuse("UnknownArgument", "mode and useInstantResolve belong to attack. " + BattleApproachFeedback.Help);
        if (args.ContainsKey("x") || args.ContainsKey("y"))
            return Refuse("UnknownArgument", "battle_preview takes targetX and targetY together, or one target ID. No coordinates were substituted.");
        string[] keys = { "targetArmyId", "targetCityId", "targetDistrictId", "targetId", "targetTileIndex" };
        string[] names = keys.Where(args.ContainsKey).ToArray();
        bool coords = args.ContainsKey("targetX") || args.ContainsKey("targetY");
        if (names.Length + (coords ? 1 : 0) > 1)
            return Refuse("AmbiguousTarget", "Provide exactly ONE target selector.");
        if (names.Length == 0 && !coords)
        {
            var contacts = view.Military.VisibleForeignArmies.Where(a => a.ArmyGuid > 0 && a.OwnerEmpireIndex != view.Meta.EmpireIndex)
                .Select(a => $"targetArmyId={a.ArmyGuid}");
            string keysShown = string.Join(", ", args.Keys.Where(k => k != "armyId" && FormationButtonChecks.Identifier(k)));
            return Refuse("MissingTarget", $"Select a visible army, city, district or tile. Visible foreign armies: {string.Join(", ", contacts)}." +
                (keysShown.Length > 0 ? $" Check keys {keysShown}." : ""));
        }
        if (args.Keys.Any(key => !(key is "armyId" or "targetX" or "targetY") &&
            !keys.Contains(key) && !PlayerRouteInput.Keys.Contains(key)))
            return Refuse("UnknownArgument", "Use one target selector. " + BattleApproachFeedback.Help);
        var request = new BattlePreviewRequestDto
        {
            ArmyGuid = armyId,
            ExpectedGameId = view.Meta.GameId,
            ExpectedTurn = view.Meta.Turn,
            ExpectedLoadId = view.Meta.LoadId
        };
        if (PlayerRouteInput.Keys.Any(args.ContainsKey))
        {
            if (!args.ContainsKey("maxTurns"))
                return Refuse("InvalidPathOptions", "Route options require a positive maxTurns. Omit all route fields for a direct preview.");
            if (!PlayerRouteInput.Parse(args, out var options, out var error)) return (null, error, "InvalidPathOptions");
            request.Approach = options;
        }
        if (coords)
        {
            if (!(ToolSessionContext.TryParseOptionalInt(args, "targetX") is int x) ||
                !(ToolSessionContext.TryParseOptionalInt(args, "targetY") is int y))
                return Refuse("MissingCoordinates", "Supply integer targetX and targetY together.");
            if (!ToolSessionContext.IsValidWorldCoord(x, y, view.Meta) || (long)y * view.Meta.WorldWidth + x > int.MaxValue)
                return Refuse("OutOfBounds", "Choose a tile in the current world.");
            request.TargetTileIndex = y * view.Meta.WorldWidth + x;
        }
        else if (names[0] == "targetTileIndex")
        {
            if (!(ToolSessionContext.TryParseOptionalInt(args, "targetTileIndex") is int tile) ||
                tile < 0 || tile >= (long)view.Meta.WorldWidth * view.Meta.WorldHeight)
                return Refuse("OutOfBounds", "Choose a tile in the current world.");
            request.TargetTileIndex = tile;
        }
        else
        {
            if (!ulong.TryParse(args[names[0]], NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) || id == 0)
                return Refuse("InvalidTarget", "Choose a numeric ID from your current view.");
            switch (names[0])
            {
                case "targetArmyId": request.TargetArmyGuid = id; break;
                case "targetDistrictId": request.TargetDistrictGuid = id; break;
                case "targetCityId": request.TargetSettlementGuid = id; break;
                case "targetId": request.TargetGuid = id; break;
            }
        }
        return (request, null, string.Empty);
    }

    internal sealed class BattlePreviewPreflightResult
    {
        public bool IsBlocked { get; set; }
        public string ErrorCode { get; set; } = string.Empty;
        public string UnavailableReason { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>Local viewer-safe battle_preview legality preflight: blocked only when the blocker is PROVABLE from viewer DTO data.</summary>
    internal static BattlePreviewPreflightResult TryPreflightBattlePreview(
        EmpireCompleteHumanView view,
        ArmyCompleteState ownArmy,
        BattlePreviewRequestDto request)
    {
        if (view?.Military == null || view.Map == null || ownArmy == null || request == null ||
            request.ArmyGuid == 0 || ownArmy.ArmyGuid != request.ArmyGuid || ownArmy.OwnerEmpireIndex != view.Meta.EmpireIndex)
            return Block("InvalidArmy", "NotOwnArmy", "Choose your own army ID.", "");
        ulong id = request.TargetArmyGuid != 0 ? request.TargetArmyGuid : request.TargetGuid;
        if (id != 0 && view.Military.OwnArmies.Any(a => a.ArmyGuid == id) ||
            view.Settlements.Any(s => s.SettlementGuid != 0 &&
                (s.SettlementGuid == request.TargetSettlementGuid || s.SettlementGuid == request.TargetGuid)))
            return Block("BattlePreviewInvalidTarget", "InvalidTarget", "Choose a visible foreign target.", "");
        if (request.TargetArmyGuid != 0 && !view.Military.VisibleForeignArmies.Any(a => a.ArmyGuid == request.TargetArmyGuid))
            return Block("BattlePreviewNotVisible", "NotVisible", BattleOrderRules.UnavailableTarget, "");
        if (request.TargetTileIndex >= 0 && view.Map.HexTilesIncluded)
        {
            var hex = view.Map.ExploredHexTiles.Find(t => t.TileIndex == request.TargetTileIndex);
            if (hex == null || !IsLiveVisibleHex(hex))
                return Block("BattlePreviewNotVisible", hex == null ? "UnderFog" : "NotVisible", BattleOrderRules.UnavailableTarget, "");
        }
        return new BattlePreviewPreflightResult();
    }

    /// <summary>Echoes the Bridge reason subdivision for an engine InvalidTarget rejection (engine only has a bool).</summary>
    internal static string FormatBattlePreviewEngineReasonHint(string? reason) =>
        ((reason ?? string.Empty).Trim().ToLowerInvariant()) switch
        {
            "notatwar" => " CAUSE: the target belongs to a Major Empire you are NOT at war with — declare war first. ",
            "lockedarmy" => " CAUSE: an involved army is locked in an active battle/siege — resolve it first. ",
            "embarkedtarget" => " CAUSE: the target is EMBARKED on water: a LAND melee army cannot attack embarked transports (disembark or use naval/ranged units). ",
            "waterlandmismatch" => " CAUSE: water/land domain mismatch — a LAND melee army cannot hit a WATER target (embark onto adjacent water, or use naval/ranged units). ",
            "standingdistrict" => " CAUSE: the target army stands on a built City/District hex — target the DISTRICT/CITY GUID instead (a same-tile army target is rejected there). ",
            _ => string.Empty
        };

    private static BattlePreviewPreflightResult Block(string errorCode, string reason, string cause, string nextSteps)
    {
        var sb = new StringBuilder(320);
        sb.Append("ERROR [").Append(errorCode).Append("]: ").Append(cause);
        sb.Append("\n- UnavailableReason=`").Append(reason)
          .Append("` (local viewer-safe preflight: this blocker is provable from data you already see, so NO Bridge/engine request was sent).");
        if (!string.IsNullOrWhiteSpace(nextSteps)) sb.Append("\n- Next steps: ").Append(nextSteps);
        return new BattlePreviewPreflightResult { IsBlocked = true, ErrorCode = errorCode, UnavailableReason = reason, Message = sb.ToString() };
    }

    private static bool IsLiveVisibleHex(HexTileCompleteState hex)
    {
        string state = hex.VisibilityState ?? string.Empty;
        return string.Equals(state, "LiveVisible", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(state, "Visible", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAdministrativeCenterDistrict(string? districtName) =>
        !string.IsNullOrEmpty(districtName) &&
        districtName.IndexOf("AdministrativeCenter", StringComparison.OrdinalIgnoreCase) >= 0;
}
