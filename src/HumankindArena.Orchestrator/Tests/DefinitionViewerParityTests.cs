using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDefinitionViewerParityTests(Action<string, Action> Run)
    {
        RunDefinitionLoadTests(Run);
        RunDefinitionPageNavigationTests(Run);
        Run("Definition inspection rejects non-owned army IDs uniformly for all players before dispatch", () =>
        {
            for (int viewer = 0; viewer < 4; viewer++)
            {
                var view = Batch2BaseView(viewer);
                var own = view.Military.OwnArmies.Single();
                own.OwnerEmpireIndex = viewer;
                var args = new Dictionary<string, string>
                {
                    ["definitionType"] = "unit", ["definitionName"] = "Unit_Era1_Scout", ["contextArmyId"] = "501"
                };
                Assert(DefinitionInspectFormatter.BuildInspectionRequest(args, view).Request != null, "Own army rejected.");
                own.OwnerEmpireIndex = (viewer + 1) % 4;
                var foreign = DefinitionInspectFormatter.BuildInspectionRequest(args, view);
                view.Military.OwnArmies.Clear();
                var missing = DefinitionInspectFormatter.BuildInspectionRequest(args, view);
                Assert(foreign.Request == null && missing.Request == null && missing.ErrorCode == "ContextNotOwned" &&
                       foreign.Error == missing.Error, "Army existence must be indistinguishable outside the viewer's own roster.");
                var legacy = DefinitionInspectFormatter.FormatFailure(new DefinitionInspectionDto
                {
                    FailureReason = "ContextNotOwned", Message = "Army 501 belongs to another empire"
                }, view);
                Assert(!legacy.Text.Contains("belongs to another empire"), "Legacy diagnostic leaked foreign ownership.");
            }
        });

        Run("Definition inspection compares visible civic choices with isolated effects and balanced budgets", () =>
        {
            var view = CivicComparisonView();
            var parent = new DefinitionInspectionRequestDto { DefinitionType = "civic", DefinitionName = "Civics_Justice01", MaxLines = 5 };
            var calls = new List<DefinitionInspectionRequestDto>();
            var outcome = DefinitionInspectionSession.TryCompareCivicAsync(parent, view, "target", (viewer, req, _) =>
            {
                Assert(viewer == view.Meta.EmpireIndex && req.DefinitionName == parent.DefinitionName, "Wrong empire or parent.");
                calls.Add(req);
                var dto = CivicCard(view, req.ChoiceName);
                if (calls.Count == 1)
                    dto.Groups[0].EffectLines.AddRange(Enumerable.Repeat(new string('x', 100), 50));
                return Task.FromResult<DefinitionInspectionDto?>(dto);
            }, CancellationToken.None).GetAwaiter().GetResult();
            Assert(outcome is { Succeeded: true } && outcome.AuditedActions.Count == 0 &&
                   !outcome.Feedback.Contains("TRUNCATED") && outcome.Feedback.Contains("Customary Laws") &&
                   outcome.Feedback.Split(new string('x', 100)).Length == 51 &&
                   outcome.Feedback.Contains("Codified Laws") && outcome.Feedback.Contains("effect for Civics_Justice01_Choice02") &&
                   !outcome.Feedback.Contains("Cache=") && !outcome.Feedback.Contains("Elapsed="),
                   "The first option crowded out the second or internal metadata reached the player.");
            string card = outcome!.Feedback;
            string joined = "";
            for (int page = 1; page <= card.Length; page++)
            {
                Assert(PanelPages.TryDefinition(card, page.ToString(), parent.MaxLines, out var part) &&
                    part.Length <= DefinitionInspectionCodes.MaxFormattedChars, "Comparison page exceeded budget.");
                joined += part[(part.IndexOf('\n') + 1)..];
                if (!part.Contains("next page=")) break;
            }
            Assert(joined == card, "Paged civic comparison lost text or duplicated a choice.");
            Assert(calls.Count == 2 && calls.Sum(q => q.MaxLines) == 5 && parent.ChoiceName.Length == 0, "Request or budget changed.");
            parent.ChoiceName = "Civics_Justice01_Choice02";
            var single = DefinitionInspectionSession.TryCompareCivicAsync(parent, view, "target", (_, _, _) =>
                throw new InvalidOperationException("An explicit single choice must never expand."), CancellationToken.None)
                .GetAwaiter().GetResult();
            Assert(single == null, "Single-choice lookup must keep its original path.");

            var args = new Dictionary<string, string>
            {
                ["definitionType"] = "civic", ["definitionName"] = parent.ChoiceName, ["choiceName"] = "Civics_Justice01_Choice01"
            };
            Assert(DefinitionInspectFormatter.BuildInspectionRequest(args, view).ErrorCode == "ConflictingCivicChoice",
                "Conflicting choice names must not silently return another choice.");
        });

        Run("Definition inspection never returns another empire's, turn's, game's or choice's result", () =>
        {
            var view = CivicComparisonView();
            var parent = new DefinitionInspectionRequestDto { DefinitionType = "civic", DefinitionName = "Civics_Justice01" };
            foreach (var change in new Action<DefinitionInspectionDto>[]
            {
                d => d.LoadId = "reloaded", d => d.LoadId = null, d => d.SandboxFrame = -1,
                d => d.ViewerEmpireIndex = 0, d => d.Turn++, d => d.GameId = "other-match", d => d.ChoiceName = "other",
                d => { d.Succeeded = false; d.Message = "private-text"; d.ViewerEmpireIndex = -1; }
            })
            {
                var result = DefinitionInspectionSession.TryCompareCivicAsync(parent, view, "target", (_, req, _) =>
                {
                    var dto = CivicCard(view, req.ChoiceName);
                    if (req.ChoiceName.EndsWith("01", StringComparison.Ordinal))
                    {
                        dto.Groups[0].SimpleEffectLines.Add("private-text");
                        change(dto);
                    }
                    return Task.FromResult<DefinitionInspectionDto?>(dto);
                }, CancellationToken.None).GetAwaiter().GetResult();
                Assert(result is { Succeeded: false, ErrorCode: "CivicComparisonIncomplete" } &&
                       result.Feedback.Contains("Effects unavailable") && !result.Feedback.Contains("private-text") &&
                       result.Feedback.Contains("effect for Civics_Justice01_Choice02"),
                       "Invalid response was surfaced, or valid sibling results were lost.");
            }
        });

        Run("Definition names use the legacy-trait evaluator and only suggest exact IDs on the player's own build menu", () =>
        {
            var view = Batch2BaseView(3);
            var trait = DefinitionInspectFormatter.BuildInspectionRequest(
                new() { ["definitionType"] = "constructible", ["definitionName"] = "LegacyTrait_Era0_Food" }, view);
            Assert(trait.Request?.DefinitionType == "factionTrait", "Legacy trait sent to a building evaluator.");
            var failure = new DefinitionInspectionDto
            {
                FailureReason = "DefinitionNotFound", DefinitionType = "unit", DefinitionName = "NavalUnit_Era4_Common_Carrack"
            };
            const string exact = "NavalUnit_Era4_Common_Carracks";
            Assert(!DefinitionInspectFormatter.FormatFailure(failure, view).Text.Contains(exact), "Invented an unlisted unit ID.");
            view.Settlements[0].AvailableConstructions.Add(new() { DefinitionName = exact, Category = "Unit" });
            Assert(DefinitionInspectFormatter.FormatFailure(failure, view).Text.Contains(exact), "Missing the visible build menu ID.");
        });

        Run("Curiosity inspection describes only visible pins, excludes undiscovered terrain and hidden rewards", () =>
        {
            var view = Batch2BaseView(1);
            const string name = "Curiosity_Era2_World_Money02";
            view.Map.VisibleCollectibles = new()
            {
                new() { DefinitionName = name, Column = 6, Row = 3, TileIndex = 234, IsVisible = true, DetectedThroughFog = true, TerritoryIndex = 777 },
                new() { DefinitionName = name, Column = 7, Row = 3, TileIndex = 235, IsVisible = false },
                new() { DefinitionName = name, Column = 8, Row = 3, TileIndex = 236, IsVisible = true, IsCollected = true }
            };
            view.Map.ExploredHexTiles = new()
            {
                new() { Column = 6, Row = 3, TileIndex = 234, TerritoryIndex = 777, TerrainType = "HiddenTerrain", VisibilityState = "GodOmniscient" }
            };
            var response = DefinitionInspectFormatter.BuildInspectionRequest(
                new() { ["definitionType"] = "resource", ["definitionName"] = name }, view);
            string text = response.Error ?? "";
            Assert(response.Request == null && response.ErrorCode == "CuriosityNotInspectable" && text.Contains("(6,3)") &&
                   !text.Contains("(7,3)") && !text.Contains("(8,3)") && !text.Contains("HiddenTerrain") && !text.Contains("777"),
                   "A hidden pin, a hidden territory, or hidden terrain was disclosed.");
        });
    }

    private static EmpireCompleteHumanView CivicComparisonView()
    {
        var view = Batch2BaseView(3);
        view.Meta.Turn = 23;
        view.Meta.GameId = "match";
        view.Meta.LoadId = "civic-load";
        view.Meta.SandboxFrame = 0;
        view.CultureAndCivics.Civics.Add(new CivicStateDto
        {
            DefinitionName = "Civics_Justice01", Status = "Available", Choices =
            {
                new() { ChoiceIndex = 0, Name = "Civics_Justice01_Choice01", LocalizedName = "Customary Laws" },
                new() { ChoiceIndex = 1, Name = "Civics_Justice01_Choice02", LocalizedName = "Codified Laws" }
            }
        });
        return view;
    }

    private static DefinitionInspectionDto CivicCard(EmpireCompleteHumanView view, string choice) => new()
    {
        ViewerEmpireIndex = view.Meta.EmpireIndex, Turn = view.Meta.Turn, GameId = view.Meta.GameId,
        LoadId = view.Meta.LoadId, SandboxFrame = view.Meta.SandboxFrame,
        Succeeded = true, DefinitionType = "civic", DefinitionName = "Civics_Justice01", ChoiceName = choice,
        Source = "Engine", CacheHit = true, CacheStatus = "Hit", ElapsedMs = 30,
        Groups = { new() { SimpleEffectLines = { "effect for " + choice } } }
    };
}
