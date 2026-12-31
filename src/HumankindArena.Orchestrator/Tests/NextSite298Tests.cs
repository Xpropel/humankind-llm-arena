using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Orders = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void NextSiteTests(Action<string, Action> run,
        Func<int, EmpireCompleteHumanView> fixture,
        Func<EmpireCompleteHumanView, int, string, bool, GameActionCommandDto?> select)
    {
        run("R298 next site separates direct placement, the fog exception and the no-post response", () =>
        {
            var spec = TurnToolCatalog.AllSpecs["found_outpost"];
            var fn = JsonSerializer.SerializeToElement(spec.OpenAiDefinition).GetProperty("function");
            var fields = fn.GetProperty("parameters").GetProperty("properties");
            string Hint(string name) => fields.GetProperty(name).GetProperty("description").GetString()!;
            string mode = Hint("mode");
            string limit = Hint("maxTurns");
            Assert(mode.Contains("LiveVisible") && mode.Contains("real move-and-found order") &&
                mode.Contains("SettlementCursorUnconfirmed means no order sent.") && mode.Contains("Check GoTo") &&
                limit.Contains("ExploredFogged") && limit.Contains("Detected alone is insufficient.") &&
                Hint("convertIntoCity").Contains("CreateCamp") && Hint("convertIntoCity").Contains("site quote") &&
                fn.GetProperty("description").GetString()!.Contains("A route alone does not confirm founding.") &&
                fields.GetProperty("mode").GetProperty("enum").EnumerateArray().Select(x => x.GetString())
                    .SequenceEqual(new[] { "direct", "move" }),
                "A settlement choice lost its scope, sight requirement or no-post distinction.");
        });

        run("R298 next site does not bind a displayed fog label as a remembered-site permission", () =>
        {
            var v = fixture(1);
            v.Meta.BridgeVersion = "0.6.20";
            FieldIdentity.Army(v, 33)!.OwnCondition = new() { OwnRosterVerified = true };
            var target = v.Map.ExploredHexTiles.Single(h => h.TileIndex == 1);
            target.VisibilityState = "ExploredFogged";
            var fog = select(v, 1, "move", false)!;
            Assert(fog.Parameters["siteSight"] == "ExploredFogged" &&
                Orders.ValidateAgainstLiveState(fog, v) == null, "Lost a remembered selection.");
            target.VisibilityState = "Detected";
            var detected = select(v, 1, "move", false);
            Assert(LiveMapDatabase.NormalizeHexVisibilityState(target.VisibilityState) == "ExploredFogged" &&
                Orders.ValidateAgainstLiveState(fog, v)?.Contains("SettlementSiteUnavailable") == true &&
                (detected == null || !detected.Parameters.ContainsKey("siteSight") &&
                    Orders.ValidateAgainstLiveState(detected, v)?.Contains("SettlementSiteUnavailable") == true),
                "Detection granted a new placement or kept a stale selection usable.");
            target.VisibilityState = "LiveVisible";
            var visible = select(v, 1, "move", false)!;
            Assert(!visible.Parameters.ContainsKey("siteSight") && Orders.ValidateAgainstLiveState(visible, v) == null &&
                Orders.ValidateAgainstLiveState(fog, v) != null && select(v, 1, "direct", false) == null,
                "A visible destination became the army's current tile or revived an old cursor.");
        });

        run("R298 next site keeps a separate successful redirect distinct from arrival and founding", () =>
        {
            var sample = new ManualMove287(marked: true);
            sample.First.IsAutoExplore = false;
            sample.First.IsOnWater = false;
            sample.A.Map.ExploredHexTiles[33].IsWater = false;
            sample.First.OwnCondition!.HasGoToAction = true;
            sample.First.GoToDestinationTileIndex = 17;
            sample.First.GoToDestinationTurn = 2;
            sample.A.Map.ExploredHexTiles[24].VisibilityState = "ExploredFogged";
            sample.A.Map.VisibleTileCount--;
            sample.Cmd.Parameters["tileIndex"] = "24";
            sample.Cmd.Parameters["maxTurns"] = "1";
            sample.Last.GoToDestinationTileIndex = 24;
            sample.Last.GoToDestinationTurn = 1;
            var outcome = Orders.VerifySimulationStateDiffOutcome(1, sample.Cmd, sample.Ticket, sample.A, sample.B);
            string line = FoundingMovement.MoveOrderLine(sample.A, sample.B, 83, 24);
            Assert(outcome.Outcome == OrderOutcomeKind.Applied && outcome.Feedback.Contains("now at `(3,2)`") &&
                outcome.Feedback.Contains("Destination (4,2) remains active. Arrival is unconfirmed.") &&
                line.Contains("prior target (7,1)") && line.Contains("selected (4,2) active. Arrival unconfirmed.") &&
                !line.Contains("reached.") && !outcome.Feedback.Contains("SettlementCursorUnconfirmed"),
                "Movement alone was treated as a failed order, arrival or settlement.");
            GameActionCommandDto? Direct(string x) => Orders.TranslateToBridgeCommand("site", "found_outpost",
                new() { ["armyId"]="83", ["mode"]="direct", ["x"]=x, ["y"]="2", ["convertIntoCity"]="false" },
                sample.B).Cmd;
            Assert(Direct("4") == null && Direct("3") is { } here && here.Parameters["tileIndex"] == "23" &&
                Orders.ValidateAgainstLiveState(here, sample.B) == null && sample.B.Settlements.Count == 0,
                "A direct selection used the route destination instead of the actual stop.");
        });

        run("R298 next site checks the current tile quote before placement and settlement status afterward", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var v = Batch2BaseView();
            v.Meta.BridgeVersion = "0.6.20";
            v.Settlements.Clear();
            v.Map.ExploredTerritories = [new() { TerritoryIndex=8, Claimed=false, OwnerEmpireIndex=-1 }];
            v.Map.ExploredHexTiles = [new() { TileIndex=0, TerritoryIndex=8, VisibilityState="ExploredFogged" }];
            string prompt = TurnPromptAssembler.Assemble(v, manuals).PromptMarkdown;
            Assert(prompt.Contains("Before direct `found_outpost`") && prompt.Contains("A separate `move_army` may stop short.") &&
                prompt.Contains("Verify the camp in `cities` > `outposts`") &&
                !prompt.Contains("Recheck the site quote in `actions:army:<armyId>` after founding.") &&
                prompt.Contains("After `move_army`, check where the army stopped.") &&
                prompt.Contains("`actions:army:<armyId>` for the army's tile only"),
                "A territory center, a route or a post-order lookup was offered as a direct placement quote.");
            string rules = manuals.ReadChapter("02")!.MarkdownContent;
            Assert(rules.Contains("Before direct placement, read `CreateCamp`") &&
                rules.Contains("`SettlementCursorUnconfirmed` means no order was sent. The cause is unknown.") &&
                rules.Contains("can redirect the army and stop short") &&
                rules.Contains("view_panel(tab=\"cities\",targetId=\"outposts\")") &&
                rules.Contains("`BeingSettled` means work has started. `Camp` confirms completion."),
                "Missing distinction between no post, changed orders, construction and completion.");
        });
    }
}
