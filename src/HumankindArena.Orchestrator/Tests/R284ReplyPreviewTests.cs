using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal static partial class CombatPreviews17Tests
{
    // The selected tile was visible when the request left. The native reader can
    // lose that view before resolving it and include an ordinary-turn instruction.
    private static void TestReplyOnlyRefusals284()
    {
        var view = BuildCombatView();
        view.Meta.BridgeVersion = "0.6.20";
        view.Military.ActiveBattles.Clear();
        var tile = view.Map.ExploredHexTiles[1];
        tile.VisibilityState = "LiveVisible";
        var foreign = view.Military.VisibleForeignArmies.Single();
        tile.VisibleArmyGuid = foreign.ArmyGuid;
        foreign.TileIndex = tile.TileIndex;
        foreign.Column = tile.Column;
        foreign.Row = tile.Row;
        string tileArgs = System.Text.Json.JsonSerializer.Serialize(
            new { armyId = OwnArmyGuid.ToString(), targetTileIndex = tile.TileIndex });
        string armyArgs = System.Text.Json.JsonSerializer.Serialize(
            new { armyId = OwnArmyGuid.ToString(), targetArmyId = foreign.ArmyGuid.ToString() });
        var sample = new BattlePreviewDto { GameId = GameId, LoadId = LoadId, Turn = Turn,
            ViewerEmpireIndex = Seat, AttackerEmpireIndex = Seat, AttackerArmyGuid = OwnArmyGuid,
            AttackerTileIndex = LiveVisibleTile, Succeeded = false, IsValid = false };
        ToolProcessOutcome Read(string json, bool reply, bool ready = false) =>
            ArchitectureUnitTests.ReadWakePreview283(view, json, sample, reply, ready);

        foreach (string reason in new[] { "NotVisible", "UnderFog", "NeedAdjacentFirst" })
        {
            bool range = reason == "NeedAdjacentFirst";
            sample.UnavailableReason = reason;
            sample.Message = reason switch
            {
                "NotVisible" => "Move a unit into vision range first, then retry.",
                "UnderFog" => "Explore toward it first (map_route / auto_explore).",
                _ => "Move the selected army before retrying."
            };
            string code = range ? "BattlePreviewNotAdjacent" : "BattlePreviewNotVisible";
            foreach (bool split in new[] { false, true })
            foreach (string json in new[] { tileArgs, armyArgs })
            {
                sample.DirectPreviewStatus = split ? (range ? "NotAdjacent" : "NotVisible") : "";
                sample.ApproachPreviewStatus = split ? "Omitted" : "";
                sample.DirectPreviewMessage = split ? sample.Message : "";
                var ordinary = Read(json, false);
                var reply = Read(json, true);
                Assert(!ordinary.Succeeded && !reply.Succeeded && ordinary.ErrorCode == code &&
                    reply.ErrorCode == code && ordinary.TargetKey == reply.TargetKey, "Refusal identity " + reason);
                string normal = ordinary.Feedback, body = reply.Feedback;
                Assert(normal.Contains(sample.Message) &&
                    normal.Contains(range ? "move_army" : "explore/scout"), "Changed ordinary hint " + reason);
                Assert(body.Contains("ERROR [" + code + "]") && body.Contains(reason) &&
                    body.Contains("READ-ONLY: NO order") && body.Contains("this reply") &&
                    !body.Contains(sample.Message), "Restricted preview still recommends movement " + reason);
                foreach (string closed in new[] { "move_army", "auto_explore", "explore/scout", "move a unit",
                    "army_upkeep", "call " + (char)96 + "attack" })
                    Assert(!body.Contains(closed, StringComparison.OrdinalIgnoreCase), "Restricted hint " + reason);
                Assert(body.Contains("[DirectEngagementPreview]") == split &&
                    body.Contains("[ApproachRoutePreview]") == split &&
                    (!split || body.Contains("Status=" + sample.DirectPreviewStatus) &&
                     body.Contains("[ApproachRoutePreview] Status=Omitted") &&
                     body.Contains(range ? "Visible=unknown" : "Visible=false")),
                    "Read status drift " + reason);
                Assert(Read(json, true, true).Feedback == body && Read(json, false).Feedback == normal,
                    "Reply mode leaked " + reason);
                var proof = ToolDeliveryProof.Capture(body, Seat, Turn, view, view, "battle_preview", json);
                Assert(proof?.HasFullBody(body) == true && !proof.HasFullBody(normal), "Refusal body binding " + reason);
            }
        }
        sample.DirectPreviewMessage = "";
        sample.DirectPreviewStatus = "Unavailable";
        sample.ApproachPreviewStatus = "Omitted";
        sample.Message = "Reader unavailable.";
        foreach (string reason in new[] { "DispatchUnavailable", "TimedOut", "ApproachUnavailable", "Stale" })
        {
            sample.UnavailableReason = reason;
            var a = Read(tileArgs, false);
            var b = Read(tileArgs, true);
            Assert(!a.Succeeded && !b.Succeeded && a.ErrorCode == b.ErrorCode && a.Feedback == b.Feedback &&
                b.Feedback.Contains(reason), "Unrelated refusal changed " + reason);
        }
        sample.UnavailableReason = "NotVisible";
        sample.LoadId = "previous-load";
        var stale = Read(tileArgs, true);
        Assert(!stale.Succeeded && stale.ErrorCode == "BattlePreviewUnavailable" &&
            !stale.Feedback.Contains("NotVisible") && !stale.Feedback.Contains("this reply"),
            "Mismatched response must stay unbound.");
    }
}
