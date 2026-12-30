using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPlayerViewBoundaryTests(Action<string, Action> Run)
    {
        RunMailbox19Tests(Run);
        static EmpireCompleteHumanView View(int seat)
        {
            var v = Batch2BaseView(seat);
            v.Meta.GameId = "match-A";
            v.Meta.BridgeVersion = "0.6.10";
            v.Military.OwnArmies[0].OwnerEmpireIndex = seat;
            v.Meta.KnownFameStandings.Add(new() { EmpireIndex = seat, IsSelf = true, EmpireName = "Self" });
            v.Meta.KnownFameStandings.Add(new() { EmpireIndex = (seat + 1) % 4, EmpireName = "Contact" });
            return v;
        }

        static void Reject(Action work)
        {
            try { work(); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("An out-of-scope payload was accepted.");
        }

        Run("Seat, game and turn binding is symmetric including seat zero", () =>
        {
            Assert(!PlayerViewBoundary.SupportsProtocol("0.6.9") && !PlayerViewBoundary.SupportsProtocol(null),
                "Bridges without viewer-bound previews must not be mounted.");
            Assert(JsonSerializer.Deserialize<TurnMetaAndVictoryState>("{}")!.EmpireIndex < 0, "Unbound seat must not default to E0.");
            for (int seat = 0; seat < 4; seat++)
            {
                var v = View(seat);
                PlayerViewBoundary.Check(v, seat, "match-A", 12);
                Reject(() => PlayerViewBoundary.Check(v, (seat + 1) % 4, "match-A", 12));
                Reject(() => PlayerViewBoundary.Check(v, seat, "match-B", 12));
                Reject(() => PlayerViewBoundary.Check(v, seat, "match-A", 13));
                v.Meta.WorldSeed = 197;
                Reject(() => PlayerViewBoundary.Check(v, seat, "match-A"));
                v.Meta.WorldSeed = 0;
                v.Map.ExploredHexTiles.Add(new() { VisibilityState = "GodOmniscient" });
                Reject(() => PlayerViewBoundary.Check(v, seat, "match-A"));
                v.Map.ExploredHexTiles.Clear();
                v.Military.OwnArmies[0].OwnerEmpireIndex = (seat + 1) % 4;
                Reject(() => PlayerViewBoundary.Check(v, seat, "match-A"));
            }
        });

        Run("Host-only leaderboard rows and admin tools are absent from every player's session", () =>
        {
            var standings = Enumerable.Range(0, 4).ToDictionary(i => i, i => (i, 7));
            for (int seat = 0; seat < 4; seat++)
            {
                var v = View(seat);
                var stars = PlayerViewBoundary.KnownStars(v, standings);
                Assert(stars.Count == 2 && stars.Keys.ToHashSet().SetEquals(new[] { seat, (seat + 1) % 4 }),
                    "Only contacted empire rows may be passed to the player.");
                var exposed = TurnToolCatalog.AllSpecs.Keys;
                foreach (string restricted in new[] { "spectator", "overview", "god_view", "human_view", "audit_views", "get_all_telegrams", "execute_actions" })
                    Assert(!exposed.Contains(restricted, StringComparer.OrdinalIgnoreCase), "Host command in player tool catalog.");
            }
        });

        Run("Only the same player on an omitted same-turn map may reuse a hex frame", () =>
        {
            var first = View(0);
            first.Map.ExploredHexTiles.Add(new() { TileIndex = 1, VisibilityState = "LiveVisible" });
            foreach (var change in new Action<EmpireCompleteHumanView>[] {
                v => v.Meta.EmpireIndex = 1, v => v.Meta.GameId = "other", v => v.Meta.Turn++,
                v => v.Meta.WorldWidth++, v => v.Meta.WorldWrap = !v.Meta.WorldWrap,
                v => v.Map.HexTilesIncluded = true })
            {
                var next = View(0);
                change(next);
                ToolSessionContext.PreserveExploredHexesIfOmitted(first, next);
                Assert(next.Map.ExploredHexTiles.Count == 0, "Stale map revived across a boundary.");
            }
            var valid = View(0);
            ToolSessionContext.PreserveExploredHexesIfOmitted(first, valid);
            Assert(valid.Map.ExploredHexTiles.Count == 1, "A valid lightweight refresh lost explored terrain.");
            Assert(EmpireTurnToolSession.NeedsFreshHexes(new[] { new LlmToolCall { Name = "map_atlas" } }),
                "A spatial refresh must read current hex visibility.");
        });

        Run("Preview routing checks the viewer even on error replies and checks the requested entity", () =>
        {
            var route = new RoutePreviewRequestDto { ArmyGuid = 12, TargetTileIndex = 9 };
            var response = new RoutePreviewResponseDto { ArmyGuid = 12, TargetTileIndex = 9, ViewerEmpireIndex = 0 };
            Assert(PlayerViewBoundary.Matches(0, route, response) && !PlayerViewBoundary.Matches(1, route, response), "Route viewer.");
            response.TargetTileIndex = 10;
            Assert(!PlayerViewBoundary.Matches(0, route, response), "Wrong route endpoint.");
            var req = new DistrictPlacementPreviewRequestDto { SettlementGuid = 7, DistrictDefinitionName = "A" };
            var preview = new DistrictPlacementPreviewResponseDto { ViewerEmpireIndex = 1, SettlementGuid = 7, DistrictDefinitionName = "A" };
            Assert(PlayerViewBoundary.Matches(1, req, preview) && !PlayerViewBoundary.Matches(0, req, preview), "Placement viewer.");
            preview.DistrictDefinitionName = "B";
            Assert(!PlayerViewBoundary.Matches(1, req, preview), "Wrong placement definition.");
            var attack = new BattlePreviewRequestDto { ArmyGuid = 2 };
            var battle = new BattlePreviewDto { ViewerEmpireIndex = 3 };
            Assert(!PlayerViewBoundary.Matches(2, attack, battle), "Foreign rejection.");
            battle.Succeeded = true;
            battle.AttackerArmyGuid = 2;
            battle.AttackerEmpireIndex = 3;
            Assert(!PlayerViewBoundary.Matches(3,attack,battle),"Missing scope and selector cannot authorize a preview.");
            attack.ExpectedGameId=battle.GameId="G";attack.ExpectedLoadId=battle.LoadId="L";attack.ExpectedTurn=battle.Turn=1;
            attack.TargetArmyGuid=battle.DefenderGuid=13;battle.DefenderEmpireIndex=1;battle.DefenderKind="Army";
            battle.BattleTileIndex=0;battle.EngineValid=false;battle.IsFinished=false;
            battle.RequestStatus="Completed";battle.ResultFrame=2;
            Assert(PlayerViewBoundary.Matches(3,attack,battle),"A scoped native rejection must survive.");
        });

        Run("Movement costs under fog cannot change a player's terrain-only plan", () =>
        {
            var v = View(0);
            var army = v.Military.OwnArmies.Single();
            v.Map.ExploredHexTiles.Add(new() { TileIndex = army.TileIndex, Row = 15, Column = 21,
                VisibilityState = "LiveVisible", NodeFlags = "Stoppable, CanGoThrough", TerrainType = "Plains" });
            v.Map.ExploredHexTiles.Add(new() { TileIndex = army.TileIndex + 1, Row = 15, Column = 22,
                VisibilityState = "ExploredFogged", NodeFlags = "Stoppable, CanGoThrough", TerrainType = "Plains" });
            var answer = new RoutePreviewResponseDto { ViewerEmpireIndex = 0, ArmyGuid = army.ArmyGuid,
                TargetTileIndex = army.TileIndex + 1, TerrainOnly = true };
            string Render() => LiveMapDatabase.FormatRoutePreview(v, army, 22, 15, answer);
            string known = Render();
            Assert(known.Contains("KNOWN TERRAIN ONLY") && !known.Contains("REACHABLE"), "Explored terrain must remain usable without a live verdict.");
            answer.TerrainOnly = false;
            answer.Succeeded = true;
            answer.Steps.Add(new() { IsExplored = true, TileIndex = army.TileIndex + 1, Row = 15, Column = 22, TurnIndex = 7, EnterCostMp = 991 });
            Assert(known == Render(), "A current road cost reached the viewer under fog.");
            v.Map.ExploredHexTiles[1].VisibilityState = "LiveVisible";
            Assert(Render().Contains("991"), "Current costs should be available under live vision.");
        });

        Run("Private messages require explicit addressing. Third parties cannot advance or evict a local inbox", () =>
        {
            var v = View(0);
            foreach (string? input in new string?[] { null, "-2", "missing", "1.2", "", "999999999999" })
            {
                var args = new Dictionary<string, string> { ["body"] = "secret" };
                if (input != null) args["empireId"] = input;
                Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("x", "send_message", args, v).Cmd == null,
                    "An invalid recipient must not become a public broadcast.");
            }
            var broadcast = SimulationOrderToolHandler.TranslateToBridgeCommand("x", "send_message",
                new() { ["empireId"] = "-1", ["body"] = "public" }, v).Cmd;
            Assert(broadcast?.Parameters["recipientEmpireIndex"] == "-1", "Explicit public send is still valid.");
            var box = new PlayerTelegramHistory(0, 2);
            var msg = new DiplomaticTelegramDto { TelegramId = 100, Turn = 12, SenderEmpireIndex = 1, RecipientEmpireIndex = 0, Message = "visible" };
            var mine = box.Deliver(msg);
            mine.Message = "mutated";
            for (int j = 0; j < 10; j++)
                Assert(box.Deliver(new() { SenderEmpireIndex = 1, RecipientEmpireIndex = 2 }) == null, "Unrelated private copy.");
            msg.TelegramId = 111;
            box.Deliver(msg);
            var rows = box.Read(new() { 1 }, 0);
            Assert(rows.Count == 2 && rows[0].Message == "visible" && rows.Select(r => r.TelegramId).SequenceEqual(new long[] { 1, 2 }),
                "Host sequence, mutation or private traffic observed in a viewer's inbox.");
            Assert(box.Read(new(), 0).Count == 0, "An unverified contact was included.");
        });

        Run("Only authorized messages reach L3 or the pageable message panel, with identical scope for all seats", () =>
        {
            for (int seat = 0; seat < 4; seat++)
            {
                var v = View(seat);
                int peer = (seat + 1) % 4, stranger = (seat + 2) % 4;
                for (int i = 0; i < 16; ++i)
                    v.IncomingTelegrams.Add(new() { SenderEmpireIndex = peer, RecipientEmpireIndex = seat, Turn = 12, Message = $"letter-{i:D2}" });
                var baseline = TurnPromptAssembler.Assemble(v, Batch2Manuals()).PromptMarkdown;
                v.IncomingTelegrams.Add(new() { SenderEmpireIndex = peer, RecipientEmpireIndex = stranger, Turn = 12, Message = "hidden-a" });
                v.IncomingTelegrams.Add(new() { SenderEmpireIndex = stranger, RecipientEmpireIndex = -1, IsPublicBroadcast = true, Turn = 12, Message = "hidden-b" });
                v.IncomingTelegrams.Add(new() { SenderEmpireIndex = peer, RecipientEmpireIndex = seat, Turn = 13, Message = "hidden-c" });
                var page = EnginePanelInspector.InspectPanel(v, "messages", $"{peer}:p2");
                Assert(page.Contains("letter-00") && !page.Contains("letter-15") && !page.Contains("hidden-"), "Pagination or filtering failed.");
                var actual = TurnPromptAssembler.Assemble(v, Batch2Manuals()).PromptMarkdown;
                Assert(actual.Contains("letter-15") && !actual.Contains("letter-00") && actual == baseline,
                    "An unrelated or future message changed the LLM input.");
            }
        });

        Run("Notebook and resume reject mismatched player, game, and future data without overwriting it", () =>
        {
            string dir = Path.Combine(Path.GetTempPath(), "hk-private-" + Guid.NewGuid().ToString("N"));
            try
            {
                var v = View(3);
                v.MemoryScratchpad = new() { EmpireIndex = 1, StrategicGoals = "foreign" };
                var own = EmpireStrategicMemoryStore.LoadOrSeed(dir, v);
                Assert(own.EmpireIndex == 3 && own.GrandStrategyAndEraPlan.Length == 0, "Wrong scratchpad was used.");
                EmpireStrategicMemoryStore.UpdateNotebook(dir, v, 12, grandStrategy: "original");
                var other = View(3);
                other.Meta.GameId = "match-B";
                Reject(() => EmpireStrategicMemoryStore.UpdateNotebook(dir, other, 12, grandStrategy: "wrong"));
                other = View(3);
                other.Meta.Turn = 11;
                Reject(() => EmpireStrategicMemoryStore.LoadOrSeed(dir, other));
                Assert(EmpireStrategicMemoryStore.LoadOrSeed(dir, v).GrandStrategyAndEraPlan == "original", "Original notes lost.");
                var reloaded=View(3);
                reloaded.Meta.LoadId="another-copy";
                Reject(()=>EmpireStrategicMemoryStore.LoadOrSeed(dir,reloaded));
                Reject(()=>EmpireStrategicMemoryStore.UpdateNotebook(dir,reloaded,12,grandStrategy:"replacement"));
                Assert(EmpireStrategicMemoryStore.LoadOrSeed(dir,v).GrandStrategyAndEraPlan=="original","Reload changed original notes.");
                string memory = Path.Combine(dir, "memory", "empire_3_memory.json");
                File.WriteAllText(memory, JsonSerializer.Serialize(new EmpireStrategicNotebookDto { EmpireIndex = 1, GameId = "match-A" }));
                Reject(() => EmpireStrategicMemoryStore.LoadOrSeed(dir, v));
                File.WriteAllText(Path.Combine(dir, "match_manifest.json"), JsonSerializer.Serialize(new { GameId = "match-A", LastRecordedTurn = 12 }));
                MatchTelemetryRecorder.ValidateResume(dir, new() { GameId = "match-A", Turn = 12 });
                Reject(() => MatchTelemetryRecorder.ValidateResume(dir, new() { GameId = "match-B", Turn = 12 }));
                Reject(() => MatchTelemetryRecorder.ValidateResume(dir, new() { GameId = "match-A", Turn = 11 }));
                Reject(()=>MatchTelemetryRecorder.ValidateResume(dir,new(){PluginVersion="0.6.17",GameId="match-A",Turn=12}));
                File.WriteAllText(Path.Combine(dir,"match_manifest.json"),JsonSerializer.Serialize(
                    new { GameId="match-A",LastRecordedTurn=12,LastLoadId="one" }));
                MatchTelemetryRecorder.ValidateResume(dir,new(){GameId="match-A",LoadId="one",Turn=12});
                Reject(()=>MatchTelemetryRecorder.ValidateResume(dir,new(){GameId="match-A",LoadId="two",Turn=12}));
            }
            finally { Batch3DeleteDirectoryBestEffort(dir); }
        });
    }
}
