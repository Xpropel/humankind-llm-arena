using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDefinitionQueueParityTests(Action<string, Action> Run)
    {
        RunR289OrderGuidanceTests(Run);
        Run("Definition replies must match the requested city, choice, name and instance in every seat", () =>
        {
            for (int i = 0; i < 4; i++)
            {
                var view = CivicComparisonView();
                view.Meta.EmpireIndex = i;
                view.Meta.SandboxFrame = 9;
                var req = new DefinitionInspectionRequestDto
                {
                    DefinitionType = "constructible", DefinitionName = "Infrastructure_T",
                    ContextCityId = view.Settlements[0].SettlementGuid.ToString()
                };
                var dto = new DefinitionInspectionDto
                {
                    DefinitionType = req.DefinitionType, DefinitionName = req.DefinitionName,
                    ViewerEmpireIndex = i, GameId = view.Meta.GameId, LoadId = view.Meta.LoadId, Turn = view.Meta.Turn, SandboxFrame = 9,
                    Source = "Engine", Succeeded = true, ContextCityId = req.ContextCityId
                };
                bool Match() => DefinitionInspectionSession.MatchesRequest(req, dto, view);
                Assert(Match(), "Own building evaluation rejected.");
                dto.ContextCityId = "9876";
                Assert(!Match(), "Accepted another city.");
                dto.ContextCityId = req.ContextCityId;
                dto.CacheHit = true;
                Assert(!Match(), "An instance must be live.");
                dto.CacheHit = false;
                dto.DefinitionName = "Infrastructure_B";
                Assert(!Match(), "Accepted a sibling card.");
                dto.DefinitionName = req.DefinitionName;
                dto.ContextUnitId = "901";
                Assert(!Match(), "Accepted unit data on a building.");
                dto.ContextUnitId = "";
                view.Settlements.Clear();
                Assert(!Match(), "Ownership was lost.");
                req = new() { DefinitionType = "civic", DefinitionName = "Civics_Justice01", ChoiceName = "Civics_Justice01_Choice01" };
                dto = CivicCard(view, req.ChoiceName);
                dto.SandboxFrame = -1;
                Assert(!Match(), "Untagged frame accepted against a known newer player frame.");
                dto.SandboxFrame = 9;
                Assert(Match(), "Explicit civic choice failed.");
                dto.ChoiceName = "Civics_Justice01_Choice02";
                Assert(!Match(), "Choice mismatch.");
                req = new() { DefinitionType = "unit", DefinitionName = "Unit_A", ContextArmyId = "123" };
                view.Military.OwnArmies = new()
                {
                    new() { ArmyGuid = 123, OwnerEmpireIndex = i, Units = { new() { UnitGuid = 456, DefinitionName = "Unit_B" } } }
                };
                dto = new()
                {
                    DefinitionType = "unit", DefinitionName = "Unit_B", ContextArmyId = "123", ContextUnitId = "456",
                    Succeeded = true, Source = "Engine", ViewerEmpireIndex = i, GameId = view.Meta.GameId, LoadId = view.Meta.LoadId,
                    Turn = view.Meta.Turn, SandboxFrame = 10
                };
                Assert(!DefinitionInspectionSession.MatchesUnit(req, dto, view), "Accepted the wrong unit type in the selected army.");
                req.DefinitionName = "Unit_B";
                Assert(Match(), "Rejected the requested unit type.");
            }
        });

        Run("Ambiguous city IDs and conflicting scalar or batch coordinates never dispatch orders", () =>
        {
            var v = Batch2BaseView();
            var ctx = new ToolSessionContext(v.Meta.Turn, 0, new(), null!, null!, null!);
            foreach (var args in new Dictionary<string, string>[]
            {
                new() { ["cityId"] = "bad", ["op"] = "clear" },
                new() { ["cityId"] = "791", ["op"] = "replace", ["index"] = "NaN" },
                new() { ["cityId"] = "791", ["op"] = "add", ["item"] = "X", ["items"] = "[\"Y\"]" },
                new() { ["cityId"] = "791", ["op"] = "add", ["item"] = "X", ["x"] = "1", ["y"] = "2", ["tileIndex"] = "3" },
                new() { ["cityId"] = "791", ["op"] = "add", ["items"] = "[{\"item\":\"X\",\"x\":2,\"column\":4,\"y\":1}]" },
                new() { ["cityId"] = "791", ["op"] = "shared", ["items"] = "[\"A\", \"B\"]" }
            })
            {
                var outcome = new EditableQueueToolHandler().ExecuteAsync(ctx, new() { Id = "bad", Name = "city_queue" },
                    TurnToolCatalog.AllSpecs["city_queue"], args, v, CancellationToken.None).GetAwaiter().GetResult();
                Assert(!outcome.Succeeded && outcome.AuditedActions.Count == 0 &&
                    outcome.ErrorCode is "InvalidCityId" or "InvalidQueueIndex" or "InvalidArguments",
                    "Ambiguous target was not rejected before submission: " + outcome.Feedback);
            }
        });

        Run("A truncated placement list cannot forward an arbitrary hidden hex to the order endpoint", () =>
        {
            var view = Batch2BaseView();
            var item = Batch2MakeConstruction(totalCount: 5, emittedCount: 1, truncated: true);
            item.DefinitionName = "Extension_Base_Industry";
            item.FailureFlags = "None";
            view.Settlements[0].AvailableConstructions.Add(item);
            view.Map.HexTilesIncluded = true;
            var ctx = new ToolSessionContext(view.Meta.Turn, 0, new(), null!, null!, null!);
            foreach (var (state, territory) in new[] { ("GodOmniscient", 3), ("ExploredFogged", 3), ("LiveVisible", 40) })
            {
                view.Map.ExploredHexTiles = new()
                {
                    new() { TileIndex = 76 + 7, Column = 7, Row = 1, TerritoryIndex = territory, VisibilityState = state }
                };
                var outcome = new EditableQueueToolHandler().ExecuteAsync(ctx, new() { Id = "test", Name = "city_queue" },
                    TurnToolCatalog.AllSpecs["city_queue"], new()
                    {
                        ["op"] = "add", ["cityId"] = "791", ["item"] = item.DefinitionName, ["x"] = "7", ["y"] = "1"
                    }, view, CancellationToken.None).GetAwaiter().GetResult();
                Assert(!outcome.Succeeded && outcome.AuditedActions.Count == 0 && outcome.ErrorCode == "PlacementUnverified",
                    "Unexpected placement result for " + state + ": " + outcome.Feedback);
            }
        });

        Run("Queue removal timeout never triggers destructive fallback commands", () =>
        {
            var script = new ScriptedObservations();
            using var http = new HttpClient(script) { BaseAddress = new Uri("http://test.invalid") };
            using var bridge = new BridgeApiClient(http);
            // Supply a real queued identity so this test reaches the timeout path.
            var view = ExplicitQueueView();
            view.Meta.GameId = "queue";
            script.Add(new GameActionBatchResponse
            {
                EmpireIndex = 0, Turn = view.Meta.Turn, TotalCommands = 1, FailedCount = 1,
                Results = { new() { ActionType = "remove_construction", ActionId = "test_0", IsTimeout = true, OrderResponse = "Timeout" } }
            });
            script.Miss();
            script.Miss();
            var ctx = new ToolSessionContext(view.Meta.Turn, 0, new(), bridge, null!, null!);
            var outcome = new EditableQueueToolHandler().ExecuteAsync(ctx, new() { Id = "test", Name = "city_queue" },
                TurnToolCatalog.AllSpecs["city_queue"], new() { ["op"] = "remove", ["index"]="0", ["cityId"] = "791" }, view, CancellationToken.None)
                .GetAwaiter().GetResult();
            Assert(!outcome.Succeeded && outcome.AuditedActions.Count == 1 && outcome.AuditedActions[0].Res.IsTimeout &&
                script.Requests.Count(s => s.StartsWith("POST ")) == 1,
                $"Removal timeout mismatch. Calls {string.Join(",",script.Requests)}, audit rows {outcome.AuditedActions.Count}, result {outcome.Feedback}");
        });

        Run("A smaller queue or a changed order alone cannot confirm the requested edit", () =>
        {
            var a = ExplicitQueueView();
            var b = ExplicitQueueView(6);
            var first=a.Settlements[0].ConstructionQueue[0];
            first.DefinitionName="District";
            first.TargetTileIndex=3;
            a.Settlements[0].ConstructionQueue.Add(new() { QueueIndex=1,DefinitionName="District",TargetTileIndex=4,ConstructionId=31 });
            var other=b.Settlements[0].ConstructionQueue[0];
            other.DefinitionName="District";
            other.TargetTileIndex=4;
            other.ConstructionId=31;
            var remove=EditableQueueToolHandler.MakeQueuePlan(a,"remove",new() { ["op"]="remove",["cityId"]="791",["index"]="1" },false);
            var move=EditableQueueToolHandler.MakeQueuePlan(a,"move",new() { ["op"]="move",["cityId"]="791",["from"]="1",["to"]="0" },false);
            Assert(!EditableQueueToolHandler.MatchesQueueEdit(a,b,remove.Orders,false),"A different tile was removed.");
            b.Settlements[0].ConstructionQueue.Add(new() { QueueIndex=1,DefinitionName="District",TargetTileIndex=3,ConstructionId=30 });
            Assert(!EditableQueueToolHandler.MatchesQueueEdit(a,b,[remove.Orders[0],move.Orders[0]],false),
                "One observed change cannot prove multiple orders.");
            Assert(EditableQueueToolHandler.MatchesQueueEdit(a,b,move.Orders,false),"Exact move was missed.");
            other.QueueIndex=1;
            b.Settlements[0].ConstructionQueue[1].QueueIndex=0;
            Assert(!EditableQueueToolHandler.MatchesQueueEdit(a,b,move.Orders,false) &&
                !EditableQueueToolHandler.MatchesQueueEdit(a,b,remove.Orders,false),"An unchanged queue confirmed an edit.");
        });
    }
}
