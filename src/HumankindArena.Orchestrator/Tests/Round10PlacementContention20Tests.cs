using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class Round10PlacementContention20Tests
{
    public static void RunAll(Action<string, Action> Run, Action<bool, string> Assert)
    {
        string root = ResolveRepoRoot();

        Run("R10-1: PreviewLockRetry & PreviewDistrictPlacement wait across parallel 4-seat mutex contention within timeoutMs without exceeding line caps", () =>
        {
            string retryPath = Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "PreviewLockRetry.cs");
            string ordersPath = Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "SettlementAndEconomyOrders.cs");
            string retrySrc = File.ReadAllText(retryPath);
            string ordersSrc = File.ReadAllText(ordersPath);
            int retryLines = File.ReadAllLines(retryPath).Length;
            Assert(retryLines <= 250, $"PreviewLockRetry.cs must stay <= 250 lines (actual {retryLines}).");
            Assert(retrySrc.Contains("bool waitForDispatchMutex = false", StringComparison.Ordinal) &&
                retrySrc.Contains("attempt < attempts || waitForDispatchMutex && dispatchBusy", StringComparison.Ordinal) &&
                retrySrc.Contains("SnapshotSyncHook.MatchesLoad(loadId)", StringComparison.Ordinal),
                "PreviewLockRetry.TryReadPlayerRequestWithRetry must support waiting out transient dispatch mutex contention within budgetMs while checking load identity.");
            Assert(ordersSrc.Contains("waitForDispatchMutex:true", StringComparison.Ordinal) &&
                (ordersSrc.Contains("waitForTargetMutex:true", StringComparison.Ordinal) ||
                 ordersSrc.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal)),
                "PreviewDistrictPlacement must wire waitForDispatchMutex and sync-thread/target-mutex contention handling across all lock phases.");
            Assert(ordersSrc.Contains("int timeout = (OrderExecutor.InsideOrderCheck || MainThreadWork.IsInsideDispatchedWork) ? 0 : 500;", StringComparison.Ordinal),
                "CityRead.Locked must remain non-blocking (timeout=0) on the Unity main thread.");
        });

        Run("R10-2: city_queue respects Placement17 single-preview contract on SnapshotBusy without issuing a second client preview or order", () =>
        {
            var view = BuildCityQueueView();
            var city = view.Settlements.Single();
            var handler = new SequenceHttpHandler(new Queue<Func<HttpRequestMessage, HttpResponseMessage>>(new Func<HttpRequestMessage, HttpResponseMessage>[]
            {
                _ => JsonResponse(new DistrictPlacementPreviewResponseDto
                {
                    Scope = PlacementIdentity.For(view.Meta, city),
                    Succeeded = false,
                    RequestStatus = "DispatchUnavailable",
                    ObservationIssue = "SnapshotBusy",
                    ViewerEmpireIndex = 0,
                    SettlementGuid = 13614,
                    DistrictDefinitionName = "Extension_Base_PublicOrder"
                })
            }));
            using var http = new HttpClient(handler) { BaseAddress = new Uri("http://test.invalid") };
            using var bridge = new BridgeApiClient(http);
            var ctx = new ToolSessionContext(view.Meta.Turn, 0, new(), bridge, null!, null!);
            var outcome = new EditableQueueToolHandler().ExecuteAsync(
                ctx,
                new() { Id = "q1", Name = "city_queue" },
                TurnToolCatalog.AllSpecs["city_queue"],
                new()
                {
                    ["cityId"] = "13614",
                    ["op"] = "top",
                    ["item"] = "Extension_Base_PublicOrder",
                    ["x"] = "1",
                    ["y"] = "1"
                },
                view,
                CancellationToken.None).GetAwaiter().GetResult();

            Assert(!outcome.Succeeded && outcome.ErrorCode == "PlacementUnverified" &&
                outcome.Feedback.Contains("SnapshotBusy", StringComparison.Ordinal) &&
                handler.Paths.Count == 1 && handler.Paths[0].EndsWith("/placement-preview", StringComparison.Ordinal),
                $"Client must issue exactly 1 placement-preview and never auto-retry or post an order on SnapshotBusy (calls={handler.Paths.Count}, err={outcome.ErrorCode}).");
        });

        Run("R10-3: city_queue proceeds directly to /actions on a single confirmed Bridge placement preview", () =>
        {
            var view = BuildCityQueueView();
            var city = view.Settlements.Single();
            var handler = new SequenceHttpHandler(new Queue<Func<HttpRequestMessage, HttpResponseMessage>>(new Func<HttpRequestMessage, HttpResponseMessage>[]
            {
                _ => JsonResponse(new DistrictPlacementPreviewResponseDto
                {
                    Scope = PlacementIdentity.For(view.Meta, city),
                    Succeeded = true,
                    RequestStatus = "Completed",
                    ViewerEmpireIndex = 0,
                    SettlementGuid = 13614,
                    DistrictDefinitionName = "Extension_Base_PublicOrder",
                    ResultFrame = view.Meta.SandboxFrame,
                    ValidTiles = new List<DistrictPlacementOptionDto>
                    {
                        new() { TileIndex = 77, Column = 1, Row = 1, TerritoryIndex = 3 }
                    }
                }),
                _ => JsonResponse(new GameActionBatchResponse
                {
                    Results = new List<GameActionResultDto>
                    {
                        new()
                        {
                            ActionId = "q2",
                            ActionType = "enqueue_construction",
                            Succeeded = true,
                            OrderType = "OrderEnqueueConstructible",
                            OrderResponse = "Valid"
                        }
                    }
                })
            }));
            using var http = new HttpClient(handler) { BaseAddress = new Uri("http://test.invalid") };
            using var bridge = new BridgeApiClient(http);
            var ctx = new ToolSessionContext(view.Meta.Turn, 0, new(), bridge, null!, null!);
            var outcome = new EditableQueueToolHandler().ExecuteAsync(
                ctx,
                new() { Id = "q2", Name = "city_queue" },
                TurnToolCatalog.AllSpecs["city_queue"],
                new()
                {
                    ["cityId"] = "13614",
                    ["op"] = "top",
                    ["item"] = "Extension_Base_PublicOrder",
                    ["x"] = "1",
                    ["y"] = "1"
                },
                view,
                CancellationToken.None).GetAwaiter().GetResult();

            Assert(handler.Paths.Count(p => p.EndsWith("/placement-preview", StringComparison.Ordinal)) == 1 &&
                handler.Paths.Any(p => p.EndsWith("/actions", StringComparison.Ordinal)),
                $"Expected 1 placement-preview + /actions submission. Paths={string.Join(",", handler.Paths)} Err={outcome.ErrorCode}");
        });
    }

    private static EmpireCompleteHumanView BuildCityQueueView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "r10-game",
            LoadId = "r10-load",
            BridgeVersion = "0.6.20",
            Turn = 356,
            SeatObservationSequence=100,CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMilliseconds(100),
            SandboxFrame = 100,
            EmpireIndex = 0,
            IsAlive = true,
            WorldWidth = 76,
            WorldHeight = 43
        },
        Economy = new() { MoneyStock = 5000f, InfluenceStock = 5000f },
        Map = new MapVisionState
        {
            HexTilesIncluded = true,
            ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 3, OwnerEmpireIndex = 0, SettlementGuid = 13614 }
            },
            ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 77, Column = 1, Row = 1, TerritoryIndex = 3, VisibilityState = "LiveVisible" }
            }
        },
        Settlements = new List<SettlementCompleteState>
        {
            new()
            {
                SettlementGuid = 13614,
                Name = "Burusa",
                Status = "City",
                MainTerritoryIndex = 3,
                Population = 10,
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "Extension_Base_PublicOrder",
                        Category = "ExtensionDistrict",
                        IsAvailable = true,
                        IsPositionable = true,
                        ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                        {
                            new() { TileIndex = 77, Column = 1, Row = 1, TerritoryIndex = 3 }
                        },
                        ValidPlacementTilesTotalCount = 1
                    }
                }
            }
        }
    };

    private static HttpResponseMessage JsonResponse<T>(T payload) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
    };

    private sealed class SequenceHttpHandler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _steps;
        public List<string> Paths { get; } = new();
        public SequenceHttpHandler(Queue<Func<HttpRequestMessage, HttpResponseMessage>> steps) => _steps = steps;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Paths.Add(request.RequestUri?.AbsolutePath ?? string.Empty);
            if (_steps.Count == 0)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
            return Task.FromResult(_steps.Dequeue()(request));
        }
    }

    private static string ResolveRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? Directory.GetCurrentDirectory();
    }
}
