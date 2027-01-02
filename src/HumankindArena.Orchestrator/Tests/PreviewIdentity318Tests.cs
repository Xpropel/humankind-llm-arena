using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPreviewIdentity318Tests(Action<string, Action> run)
    {
        const string marker = "Synthetic preview notice.";
        const string direct = """{"armyId":"33","targetArmyId":"500"}""";
        const string routed = """{"armyId":"33","targetArmyId":"500","maxTurns":2}""";

        static EmpireCompleteHumanView Page(int seat)
        {
            var view = FieldView(seat);
            view.Meta.BridgeVersion = "0.6.20";
            view.Meta.IsAlive = true;
            view.Map.ExploredHexTiles[0].VisibleArmyGuid = 33;
            return view;
        }

        static BattlePreviewDto Refusal(EmpireCompleteHumanView view) => new()
        {
            ViewerEmpireIndex = view.Meta.EmpireIndex, GameId = view.Meta.GameId,
            LoadId = view.Meta.LoadId, Turn = view.Meta.Turn,
            AttackerEmpireIndex = view.Meta.EmpireIndex, AttackerArmyGuid = 33, AttackerTileIndex = 0,
            UnavailableReason = "NotVisible", Message = marker
        };

        static void Check(EmpireCompleteHumanView view, BattlePreviewDto reply, string json, bool bound)
        {
            var args = TurnToolCatalog.ParseArgumentsToStringMap("battle_preview", json);
            var request = InspectionAndMetaToolHandler.BuildBattlePreviewRequest(args, view, 33).Request;
            foreach (bool wake in new[] { false, true })
            {
                // This fixture serializes the DTO and checks for exactly one preview and zero orders.
                var result = ReadWakePreview283(view, json, reply, wake, wake);
                string body = result.Feedback;
                Assert(!result.Succeeded && ReferenceEquals(result.UpdatedView, view) &&
                    result.TargetKey == "battle_preview:33" && result.PreviewIssue == null,
                    "An unavailable preview changed the selection, recorded a route or changed the page.");
                if (!bound)
                    Assert(result.ErrorCode == "BattlePreviewUnavailable" && body.Contains("NO order was dispatched") &&
                        !body.Contains(marker) && !body.Contains(reply.UnavailableReason) &&
                        !body.Contains("[DirectEngagementPreview]") && !body.Contains("[ApproachRoutePreview]"),
                        "An unbound preview reached the player.");
                else if (reply.UnavailableReason == "NotVisible")
                    Assert(result.ErrorCode == "BattlePreviewNotVisible" && body.Contains("NotVisible") &&
                        body.Contains(marker) == !wake && body.Contains("[DirectEngagementPreview]") ==
                            !string.IsNullOrEmpty(reply.DirectPreviewStatus),
                        "A valid refusal changed its ordinary or restricted guidance.");
                else
                    Assert(result.ErrorCode == "BattlePreviewUnavailable" && body.Contains(marker) && body.Contains("Stale"),
                        "An early stale response was mistaken for a conflicting identity.");
            }
            Assert(request != null && (request.Approach != null) == (json == routed) &&
                PlayerViewBoundary.Matches(view.Meta.EmpireIndex, request, reply) == bound,
                "The preview boundary misclassified a refusal.");
        }

        run("R318 direct and routed refusals reject another explicitly reported attacker", () =>
        {
            foreach (int seat in new[] { 0, 1 })
            foreach (string json in new[] { direct, routed })
            {
                var view = Page(seat);
                var p = Refusal(view);
                p.DirectPreviewStatus = "NotVisible";
                p.ApproachPreviewStatus = json == direct ? "Omitted" : "NotVisible";
                Check(view, p, json, true);
                p.AttackerEmpireIndex = -2;
                Check(view, p, json, false);
                p.AttackerEmpireIndex = int.MinValue;
                Check(view, p, json, false);
                p.AttackerEmpireIndex = 1 - seat;
                Check(view, p, json, false);
                p.AttackerArmyGuid = 0;
                Check(view, p, json, false);
                p.AttackerArmyGuid = 34;
                p.AttackerEmpireIndex = seat;
                Check(view, p, json, false);
                p.AttackerEmpireIndex = -1;
                Check(view, p, json, false);
            }
        });

        run("R318 legacy refusals retain matching and unreported attacker fields independently", () =>
        {
            var view = Page(1);
            view.Meta.BridgeVersion = "0.6.17";
            var p = Refusal(view);
            Check(view, p, direct, true);
            p.AttackerArmyGuid = 0;
            Check(view, p, direct, true);
            p.AttackerEmpireIndex = -1;
            p.AttackerArmyGuid = 33;
            Check(view, p, direct, true);
            p.AttackerEmpireIndex = 0;
            Check(view, p, direct, false);
            p.AttackerEmpireIndex = -1;
            p.AttackerArmyGuid = 34;
            Check(view, p, direct, false);
        });

        run("R318 an early preview without attacker fields still requires the same load and viewer", () =>
        {
            var view = Page(1);
            var m = view.Meta;
            var raw = JsonSerializer.Serialize(new
            {
                m.GameId, m.LoadId, m.Turn, ViewerEmpireIndex = m.EmpireIndex,
                UnavailableReason = "Stale", DirectPreviewStatus = "Stale",
                ApproachPreviewStatus = "Omitted", Message = marker
            });
            var p = JsonSerializer.Deserialize<BattlePreviewDto>(raw)!;
            Assert(p.AttackerArmyGuid == 0 && p.AttackerEmpireIndex == -1, "Missing attacker defaults changed.");
            Check(view, p, direct, true);
            p.LoadId += "-other";
            Check(view, p, direct, false);
            p.LoadId = m.LoadId;
            p.ViewerEmpireIndex = 0;
            Check(view, p, direct, false);
        });
    }
}
