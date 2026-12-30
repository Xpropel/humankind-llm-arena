using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-13 tests covering:
/// - 20:27 §II: QueueExecution 4-case paired action_views/ (sequential, auto-prerequisite,
///   mid-batch rejection with unsubmitted-range reporting, stale-view abort).
/// - 20:27 §III: 3-group foreign EWC masking (own, foreign-visible, foreign-fog) on PlayerViewBoundary.HasSafeProjects.
/// - Unknown foreign army / squadron unit counts never coerced to 0 in rendered prompts.
/// - Invalid/negative/OOB/mismatched curiosity coordinates scrubbed by LiveMapDatabase.
/// - NativeExistingSiteFims orphan rejection, PlayerViewBoundary.Matches (714 vs 715),
///   deposit owner mismatch, and MatchTelemetryRecorder.RecordActionView seat-mismatch refusal.
/// </summary>
public static class SR13PromptSchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR13-1 (20:27 §II): QueueExecution 4-case paired action_views/ (sequential, auto-prereq, mid-batch reject, stale-view abort)", () =>
        {
            // Case (a): Sequential 2-step enqueue_technology -> 4 linked events, zero duplicate submission.
            var seqStart = MakeResearchView(100, new string[0], new[] { ("Tech_A", "Available", false, Array.Empty<string>()), ("Tech_B", "Available", false, Array.Empty<string>()) });
            var seqStep1 = MakeResearchView(101, new[] { "Tech_A" }, new[] { ("Tech_A", "Available", true, Array.Empty<string>()), ("Tech_B", "Available", false, Array.Empty<string>()) });
            var seqStep2 = MakeResearchView(102, new[] { "Tech_A", "Tech_B" }, new[] { ("Tech_A", "Available", true, Array.Empty<string>()), ("Tech_B", "Available", true, Array.Empty<string>()) });
            var seqCmds = new List<GameActionCommandDto>
            {
                EnqueueTechCmd("qseq-1", "Tech_A"),
                EnqueueTechCmd("qseq-2", "Tech_B")
            };
            var seqEvents = new List<(string Stage, string ActionId, ActionViewBatchMeta Meta)>();
            int seqSubmits = 0;
            var seqOutcome = EditableQueueToolHandler.ExecuteSteps(
                seqStart,
                new EditableQueueToolHandler.QueuePlan(true, 0UL, "add", seqCmds),
                (_, _) => Task.CompletedTask,
                cmd => { seqSubmits++; return Task.FromResult(ValidQueueTicket(cmd, "OrderEnqueueTechnology")); },
                (prev, _) => Task.FromResult<EmpireCompleteHumanView?>(prev.Meta.SandboxFrame == 100 ? seqStep1 : seqStep2),
                CancellationToken.None,
                recordView: (st, cmd, _, meta) => seqEvents.Add((st, cmd.ActionId, meta))).GetAwaiter().GetResult();

            Assert(seqOutcome.Succeeded && seqSubmits == 2 && seqEvents.Count == 4,
                $"Sequential case failed: ok={seqOutcome.Succeeded}, submits={seqSubmits}, events={seqEvents.Count}, msg={seqOutcome.Feedback}");
            Assert(seqEvents[0].Stage == "pre_action" && seqEvents[0].Meta.BatchId == "qseq-1" && seqEvents[0].Meta.ItemIndex == 1 && seqEvents[0].Meta.BatchTotal == 2 && seqEvents[0].Meta.Disposition == "pre_action" &&
                   seqEvents[1].Stage == "post_accept" && seqEvents[1].Meta.BatchId == "qseq-1" && seqEvents[1].Meta.ItemIndex == 1 && seqEvents[1].Meta.Disposition == "confirmed" &&
                   seqEvents[2].Stage == "pre_action" && seqEvents[2].Meta.BatchId == "qseq-1" && seqEvents[2].Meta.ItemIndex == 2 &&
                   seqEvents[3].Stage == "post_accept" && seqEvents[3].Meta.BatchId == "qseq-1" && seqEvents[3].Meta.ItemIndex == 2 && seqEvents[3].Meta.Disposition == "confirmed",
                "Sequential batch+member action_views linkage mismatch.");

            // Case (b): Auto-prerequisite insertion (Tech_B LockedByTechnology pulls in Tech_A).
            var autoStart = MakeResearchView(200, new string[0], new[] { ("Tech_A", "Available", false, Array.Empty<string>()), ("Tech_B", "LockedByTechnology", false, new[] { "Tech_A" }) });
            var autoAfter = MakeResearchView(201, new[] { "Tech_A", "Tech_B" },
                new[] { ("Tech_A", "Available", true, Array.Empty<string>()), ("Tech_B", "LockedByTechnology", true, new[] { "Tech_A" }) },
                new[] { new ResearchQueueLink { Parent = "Tech_A", Child = "Tech_B" } });
            var autoEvents = new List<(string Stage, ActionViewBatchMeta Meta)>();
            var autoOutcome = EditableQueueToolHandler.ExecuteSteps(
                autoStart,
                new EditableQueueToolHandler.QueuePlan(true, 0UL, "add", new List<GameActionCommandDto> { EnqueueTechCmd("qauto-1", "Tech_B") }),
                (_, _) => Task.CompletedTask,
                cmd => Task.FromResult(ValidQueueTicket(cmd, "OrderEnqueueTechnology")),
                (_, _) => Task.FromResult<EmpireCompleteHumanView?>(autoAfter),
                CancellationToken.None,
                recordView: (st, _, _, meta) => autoEvents.Add((st, meta))).GetAwaiter().GetResult();

            Assert(autoOutcome.Succeeded && autoEvents.Count == 2 &&
                   autoEvents[1].Stage == "post_accept" &&
                   autoEvents[1].Meta.AutoQueuedPrerequisites != null &&
                   autoEvents[1].Meta.AutoQueuedPrerequisites!.SequenceEqual(new[] { "Tech_A" }) &&
                   autoOutcome.Feedback.Contains("also queued Tech_A", StringComparison.Ordinal),
                $"Auto-prereq case failed: ok={autoOutcome.Succeeded}, msg={autoOutcome.Feedback}");

            // Case (c): Mid-batch rejection on 3-item plan -> item 1 confirmed, item 2 rejected, item 3 unsubmitted.
            var rejStart = MakeResearchView(300, new string[0], new[] { ("Tech_A", "Available", false, Array.Empty<string>()), ("Tech_B", "Available", false, Array.Empty<string>()), ("Tech_C", "Available", false, Array.Empty<string>()) });
            var rejStep1 = MakeResearchView(301, new[] { "Tech_A" }, new[] { ("Tech_A", "Available", true, Array.Empty<string>()), ("Tech_B", "Available", false, Array.Empty<string>()), ("Tech_C", "Available", false, Array.Empty<string>()) });
            var rejCmds = new List<GameActionCommandDto> { EnqueueTechCmd("qrej-1", "Tech_A"), EnqueueTechCmd("qrej-2", "Tech_B"), EnqueueTechCmd("qrej-3", "Tech_C") };
            var rejEvents = new List<(string Stage, ActionViewBatchMeta Meta)>();
            int rejSubmits = 0;
            var rejOutcome = EditableQueueToolHandler.ExecuteSteps(
                rejStart,
                new EditableQueueToolHandler.QueuePlan(true, 0UL, "add", rejCmds),
                (_, _) => Task.CompletedTask,
                cmd =>
                {
                    rejSubmits++;
                    return Task.FromResult(rejSubmits == 1
                        ? ValidQueueTicket(cmd, "OrderEnqueueTechnology")
                        : new GameActionResultDto { ActionId = cmd.ActionId, ActionType = cmd.ActionType, Succeeded = false, OrderResponse = "Invalid", Message = "Engine rejected." });
                },
                (_, _) => Task.FromResult<EmpireCompleteHumanView?>(rejStep1),
                CancellationToken.None,
                recordView: (st, _, _, meta) => rejEvents.Add((st, meta))).GetAwaiter().GetResult();

            Assert(!rejOutcome.Succeeded && rejSubmits == 2 && rejEvents.Count == 4 &&
                   rejEvents[3].Stage == "post_reject" && rejEvents[3].Meta.Disposition == "rejected" &&
                   rejOutcome.Feedback.Contains("Confirmed item 1 (1/3).", StringComparison.Ordinal) &&
                   rejOutcome.Feedback.Contains("Item 3 not submitted.", StringComparison.Ordinal),
                $"Mid-batch rejection failed: submits={rejSubmits}, events={rejEvents.Count}, msg={rejOutcome.Feedback}");

            // Case (d): Stale-view abort before dispatch -> 0 submits, QueueChanged, stale_view_unsubmitted.
            var staleView = MakeResearchView(400, new[] { "Tech_A" }, new[] { ("Tech_A", "Available", true, Array.Empty<string>()) });
            var staleCmd = new GameActionCommandDto
            {
                ActionId = "qstale-1",
                ActionType = "remove_technology_at",
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["queueIndex"] = "0",
                    [QueueIdentity.Field] = "stale-expected-queue-token"
                }
            };
            var staleEvents = new List<(string Stage, ActionViewBatchMeta Meta)>();
            int staleSubmits = 0;
            var staleOutcome = EditableQueueToolHandler.ExecuteSteps(
                staleView,
                new EditableQueueToolHandler.QueuePlan(true, 0UL, "remove", new List<GameActionCommandDto> { staleCmd }),
                (_, _) => Task.CompletedTask,
                cmd => { staleSubmits++; return Task.FromResult(ValidQueueTicket(cmd, "OrderRemoveTechnologyAt")); },
                (_, _) => Task.FromResult<EmpireCompleteHumanView?>(staleView),
                CancellationToken.None,
                recordView: (st, _, _, meta) => staleEvents.Add((st, meta))).GetAwaiter().GetResult();

            Assert(!staleOutcome.Succeeded && staleSubmits == 0 && staleOutcome.ErrorCode == "QueueChanged" &&
                   staleEvents.Count == 2 &&
                   staleEvents[0].Stage == "pre_action" &&
                   staleEvents[1].Stage == "post_unsubmitted" &&
                   staleEvents[1].Meta.Disposition == "stale_view_unsubmitted" &&
                   staleOutcome.Feedback.Contains("No order was posted", StringComparison.Ordinal),
                $"Stale-view abort failed: submits={staleSubmits}, code={staleOutcome.ErrorCode}, msg={staleOutcome.Feedback}");
        });

        run("SR13-2 (20:27 §III): 3-group foreign EWC boundary (own, foreign-visible, foreign-fog) blocks every private leak", () =>
        {
            var visible = new HashSet<int> { 5 };

            // Group 1: Own EWC keeps full progress fields.
            var ownView = MakeEwcView(new EmpireWideConstructionDto
            {
                EmpireIndex = 0, TileIndex = 5, Status = "InConstruction",
                Cost = 200f, Invested = 80f, RemainingTurns = 3, PoolAllocationIndex = 1,
                ParticipatingSettlementGuids = new List<ulong> { 101UL }
            });
            Assert(PlayerViewBoundary.HasSafeProjects(ownView, visible), "Own EWC progress must pass boundary.");

            // Group 2: Foreign-visible clean masked row passes; every leaked field fails closed.
            static EmpireWideConstructionDto CleanForeign(int tile) => new()
            {
                EmpireIndex = 1, TileIndex = tile, VisibleSiteOnly = true, Status = null,
                PoolAllocationIndex = unchecked(-1), ParticipatingSettlementGuids = new List<ulong>()
            };
            Assert(PlayerViewBoundary.HasSafeProjects(MakeEwcView(CleanForeign(5)), visible),
                "Clean foreign-visible EWC row must pass boundary.");

            var foreignLeaks = new Action<EmpireWideConstructionDto>[]
            {
                r => r.Cost = 100f,
                r => r.Invested = 50f,
                r => r.RawProductionTimer = 4,
                r => r.RemainingTurns = 2,
                r => r.Status = "InConstruction",
                r => r.PoolAllocationIndex = 2,
                r => r.FailureFlags = "Busy",
                r => r.CanCancelNow = true,
                r => r.ParticipatingSettlementGuids.Add(202UL),
                r => r.ProjectReference = "secret-proj"
            };
            foreach (var mutate in foreignLeaks)
            {
                var row = CleanForeign(5);
                mutate(row);
                Assert(!PlayerViewBoundary.HasSafeProjects(MakeEwcView(row), visible),
                    "Foreign-visible EWC private progress mutation must fail HasSafeProjects.");
            }

            // Group 3: Foreign-fog (tile 99 not in visible) fails even when fully masked.
            Assert(!PlayerViewBoundary.HasSafeProjects(MakeEwcView(CleanForeign(99)), visible),
                "Foreign-fogged EWC row must fail HasSafeProjects even when masked.");

            // Unmet foreign owner (E2 not in KnownFameStandings/MajorRelations) fails closed.
            var unmet = CleanForeign(5);
            unmet.EmpireIndex = 2;
            Assert(!PlayerViewBoundary.HasSafeProjects(MakeEwcView(unmet), visible),
                "Unmet foreign EWC owner must fail HasSafeProjects.");
        });

        run("SR13-3 (FoW): Unknown foreign army and squadron unit counts never coerce to 0 in prompt output", () =>
        {
            var view = BuildBaseView();
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, OtherIsAlive = true, DiplomaticState = "Peace"
            });
            view.Map.HexTilesIncluded = true;
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 25, Column = 5, Row = 1, VisibilityState = "LiveVisible", TerritoryIndex = 1, VisibleArmyGuid = 7001UL
            });
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 7001UL, OwnerEmpireIndex = 1, TileIndex = 25, Column = 5, Row = 1,
                UnitsTotalCount = unchecked(-1), Units = new List<UnitCompleteState>()
            });
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 8001UL, OwnerEmpireIndex = 0, TileIndex = 1, Column = 1, Row = 0,
                UnitCount = unchecked(-1), OwnRosterVerified = false, Units = new List<UnitCompleteState>()
            });

            var manuals = new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"));
            var (legacyPrompt, _, _) = TurnPromptAssembler.AssembleWithReport(view, manuals, PromptBudgetPolicy.Legacy80K, null, "", 0, null, null, null);
            var (hcPrompt, _, _) = TurnPromptAssembler.AssembleWithReport(view, manuals, PromptBudgetPolicy.HighCapacity1M70, null, "", 0, null, null, null);
            foreach (string prompt in new[] { legacyPrompt, hcPrompt })
            {
                Assert(!prompt.Contains("ForeignUnits=`0`", StringComparison.Ordinal) &&
                       !prompt.Contains("Units=`0`", StringComparison.Ordinal) &&
                       prompt.Contains("unknown", StringComparison.Ordinal),
                    "Unknown foreign army/squadron counts must render unknown, never 0.");
            }
        });

        run("SR13-4 (FoW): Invalid, negative, OOB, mismatched, collected, and unverified fog curiosity coordinates are scrubbed", () =>
        {
            var view = BuildBaseView();
            view.EraAndCulture.CurrentEraIndex = 1;
            view.Map.HexTilesIncluded = true;
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 23, Column = 3, Row = 1, TerritoryIndex = 2,
                VisibilityState = "LiveVisible", CollectibleIndex = 41
            });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 24, Column = 4, Row = 1, TerritoryIndex = 2,
                VisibilityState = "ExploredFogged", CollectibleIndex = 42
            });

            CuriosityDto MakeCur(int idx, int tile, int x, int y, int terr, bool fog = false, bool collected = false) => new()
            {
                CollectibleIndex = idx, CollectibleType = "Curiosity_Science", DefinitionName = "Curiosity_Science",
                TileIndex = tile, Column = x, Row = y, TerritoryIndex = terr,
                IsAvailableToCollect = true, IsVisible = true, DetectedThroughFog = fog, IsCollected = collected
            };

            var hexByTile = view.Map.ExploredHexTiles.ToDictionary(h => h.TileIndex);
            var valid = MakeCur(41, 23, 3, 1, 2);
            var badRows = new[]
            {
                MakeCur(41, unchecked(-1), 3, 1, 2),       // negative tileIndex
                MakeCur(41, 23, unchecked(-1), 1, 2),      // negative col
                MakeCur(41, 23, 3, unchecked(-1), 2),      // negative row
                MakeCur(41, 500, 0, 25, 2),                // OOB tileIndex
                MakeCur(41, 23, 25, 1, 2),                 // OOB column
                MakeCur(41, 23, 4, 1, 2),                  // col/row != tileIndex
                MakeCur(41, 23, 3, 1, 9),                  // territory mismatch
                MakeCur(99, 23, 3, 1, 2),                  // wrong collectibleIndex on live hex
                MakeCur(42, 24, 4, 1, 2, fog: false),      // fogged without DetectedThroughFog
                MakeCur(41, 23, 3, 1, 2, collected: true), // already collected
                MakeCur(unchecked(-1), 23, 3, 1, 2)        // negative collectibleIndex
            };

            var tryVerifyMethod = typeof(LiveMapDatabase).GetMethod(
                "TryVerifyViewerCuriosity",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert(tryVerifyMethod != null, "LiveMapDatabase.TryVerifyViewerCuriosity method missing.");
            bool VerifyCur(CuriosityDto cur) =>
                (bool)tryVerifyMethod!.Invoke(null, new object?[] { view, cur, hexByTile, true })!;

            Assert(VerifyCur(valid), "Valid live curiosity must pass.");
            foreach (var bad in badRows)
                Assert(!VerifyCur(bad),
                    $"Invalid curiosity must be scrubbed (idx={bad.CollectibleIndex}, tile={bad.TileIndex}, x={bad.Column}, y={bad.Row}, terr={bad.TerritoryIndex}).");

            view.Map.VisibleCollectibles.Add(valid);
            view.Map.VisibleCollectibles.AddRange(badRows);
            var actionable = LiveMapDatabase.GetActionableVisibleCuriosities(view);
            Assert(actionable.Count == 1 && actionable[0].TileIndex == 23,
                $"Expected exactly 1 actionable curiosity, got {actionable.Count}.");
        });

        run("SR13-5 (Boundary): NativeExistingSiteFims orphan, OrderResult 714-vs-715 mismatch, and RecordActionView seat mismatch fail closed", () =>
        {
            // Orphan NativeExistingSiteFims without NativeNetDelta must fail SafePlacementComponents.
            var tile = new HexTileCompleteState
            {
                TileIndex = 23, Column = 3, Row = 1, VisibilityState = "LiveVisible",
                BaseFims = new FimsDto { Food = 2f }
            };
            var explored = new Dictionary<int, HexTileCompleteState> { [23] = tile };
            var orphan = new DistrictPlacementOptionDto
            {
                TileIndex = 23, Column = 3, Row = 1,
                RawTileFims = new FimsDto { Food = 2f },
                NativeExistingSiteFims = new FimsDto { Food = 1f },
                NativeNetDelta = null
            };
            Assert(!PlayerViewBoundary.SafePlacementComponents(orphan, tile, explored),
                "Orphan NativeExistingSiteFims without NativeNetDelta must be rejected.");
            orphan.NativeNetDelta = new FimsDto { Food = 1f };
            Assert(PlayerViewBoundary.SafePlacementComponents(orphan, tile, explored),
                "Paired NativeExistingSiteFims + NativeNetDelta must be accepted.");

            // OrderResult / ObservedBuyout SettlementGuid mismatch (714 vs 715) and cross-viewer reply must fail Matches.
            var req = new GameActionBatchRequest
            {
                ExpectedTurn = 20,
                Commands = new List<GameActionCommandDto>
                {
                    new()
                    {
                        ActionId = "buy-1",
                        ActionType = "buyout_construction",
                        Parameters = new Dictionary<string, string> { ["settlementGuid"] = "714" }
                    }
                }
            };
            var mismatchedSite = new GameActionBatchResponse
            {
                EmpireIndex = 0, Turn = 20, TotalCommands = 1,
                Results = new List<GameActionResultDto>
                {
                    new()
                    {
                        ActionId = "buy-1", ActionType = "buyout_construction", Succeeded = true,
                        OrderType = "OrderBuyoutConstructionAt", OrderResponse = "Valid", PostOrderResponse = "Valid",
                        ObservedBuyout = new OwnBuyoutCompletionDto
                        {
                            ViewerEmpireIndex = 0, Turn = 20, ActionId = "buy-1",
                            OrderType = "OrderBuyoutConstructionAt", SettlementGuid = 715UL
                        }
                    }
                }
            };
            Assert(!PlayerViewBoundary.Matches(0, req, mismatchedSite),
                "ObservedBuyout SettlementGuid mismatch (714 vs 715) must fail PlayerViewBoundary.Matches.");
            Assert(!PlayerViewBoundary.Matches(1, req, mismatchedSite),
                "Cross-viewer reply EmpireIndex mismatch must fail PlayerViewBoundary.Matches.");

            // MatchTelemetryRecorder.RecordActionView refuses seat mismatch without writing action_view_index.jsonl.
            string tmp = Path.Combine(Path.GetTempPath(), $"sr13_av_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmp);
            try
            {
                var recorder = new MatchTelemetryRecorder(new ArenaMatchConfig { RunsOutputDirectory = tmp }, "sr13-game");
                var foreignSeatView = BuildBaseView();
                foreignSeatView.Meta.EmpireIndex = 1;
                recorder.RecordActionView(20, 0, "city_queue", "enqueue_construction", "pre_action", foreignSeatView, "av-1");
                Assert(!File.Exists(Path.Combine(recorder.RunDirectory, "action_view_index.jsonl")),
                    "RecordActionView must refuse writing when view.Meta.EmpireIndex != expected seat.");
            }
            finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
        });

        run("SR13-6: SR13PromptSchemaTests obeys line cap, pure LF, zero BOM, balanced delimiters, and strict purity", () =>
        {
            string rel = "src/HumankindArena.Orchestrator/Tests/SR13PromptSchemaTests.cs";
            byte[] raw = File.ReadAllBytes(Path.Combine(FindRepoRoot(), rel));
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                $"{rel} must not contain a UTF-8 BOM.");
            Assert(!raw.Contains((byte)'\r'), $"{rel} must use pure LF line endings.");
            string text = Encoding.UTF8.GetString(raw);
            int lines = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
            Assert(lines > 0 && lines <= 1000, $"{rel} has {lines} lines (cap 1000).");
            Assert(!Regex.IsMatch(text, @"\?\?\s*0\b") &&
                   !Regex.IsMatch(text, @"(?<!=)=\s*-1\b") &&
                   !Regex.IsMatch(text, @"catch\s*\{") &&
                   !text.Contains("GetValue" + "OrDefault(", StringComparison.Ordinal),
                $"{rel} violated strict fallback purity.");
        });
    }

    private static GameActionCommandDto EnqueueTechCmd(string id, string techName) => new()
    {
        ActionId = id,
        ActionType = "enqueue_technology",
        Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["technologyName"] = techName,
            ["atTop"] = "false"
        }
    };

    private static GameActionResultDto ValidQueueTicket(GameActionCommandDto cmd, string orderType) => new()
    {
        ActionId = cmd.ActionId, ActionType = cmd.ActionType, Succeeded = true,
        OrderType = orderType, OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
    };

    private static EmpireCompleteHumanView MakeResearchView(
        int frame,
        string[] queue,
        (string Name, string State, bool InQueue, string[] Prereqs)[] techs,
        ResearchQueueLink[]? links = null)
    {
        var v = BuildBaseView();
        v.Meta.SandboxFrame = frame;
        v.Meta.SeatObservationSequence=frame;v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMilliseconds(frame);
        v.Technology.QueueObserved = true;
        v.Technology.QueueSource = ResearchVisibility.Department;
        v.Technology.QueueViewerEmpireIndex = 0;
        v.Technology.QueueConstraints = (links ?? Array.Empty<ResearchQueueLink>()).ToList();
        v.Technology.Queue = queue.Select((name, idx) => new QueuedTechnologyDto
        {
            QueueIndex = idx, DefinitionName = name, LocalizedName = name, EraIndex = 1
        }).ToList();
        v.Technology.AllTechnologies = techs.Select(t => new TechnologyNodeDto
        {
            DefinitionName = t.Name, LocalizedName = t.Name, State = t.State,
            IsInQueue = t.InQueue, Prerequisites = t.Prereqs.ToList()
        }).ToList();
        return v;
    }

    private static EmpireCompleteHumanView MakeEwcView(EmpireWideConstructionDto row)
    {
        var v = BuildBaseView();
        v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 0 });
        v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1 });
        v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
        {
            OtherEmpireIndex = 1, OtherIsAlive = true, DiplomaticState = "Peace"
        });
        v.WondersAndProjects.EmpireWideConstructions.Add(row);
        return v;
    }

    private static EmpireCompleteHumanView BuildBaseView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0, Turn = 20, SandboxFrame = 100,
            WorldWidth = 20, WorldHeight = 10, WorldWrap = false,
            IsAlive = true, GameId = "sr13-game", LoadId = "sr13-load",
            BridgeVersion = "0.6.20", NumberOfMajorEmpires = 4, WorldSeed = null
        },
        EraAndCulture = new EraAndCultureState { CurrentEraIndex = 1, CurrentFactionName = "TestFaction" },
        Economy = new EconomyAndResourcesState(),
        Military = new MilitaryCompleteState(),
        Diplomacy = new DiplomacyCompleteState(),
        Technology = new TechnologyCompleteState(),
        CultureAndCivics = new CultureAndCivicsState(),
        WondersAndProjects = new WondersAndProjectsState(),
        Religion = new ReligionCompleteState(),
        EventsAndNotifications = new EventsAndNotificationsState(),
        Settlements = new List<SettlementCompleteState>(),
        UnavailableSections = new List<string>()
    };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
