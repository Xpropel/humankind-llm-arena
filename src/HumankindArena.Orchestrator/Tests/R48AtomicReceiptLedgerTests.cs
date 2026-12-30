using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunR48AtomicReceiptLedgerTests(Action<string, Action> run)
    {
        static string NewTempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "r48-ledger-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        static void Cleanup(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
            catch { }
        }

        static bool HasUtf8Bom(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            return bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        }

        run("R48-1: Exact field preservation, manifest accuracy, and UTF-8 without BOM", () =>
        {
            string dir = NewTempDir();
            try
            {
                var ledger = new AtomicOrderReceiptLedger(dir);
                string beforeSha = AtomicOrderReceiptLedger.ComputeViewSha256("{\"frame\":100}")!;
                string afterSha = AtomicOrderReceiptLedger.ComputeViewSha256("{\"frame\":101}")!;
                var flags = new List<string> { "CannotMoveOnWater" };
                var readings = new List<OrderValidationReading>
                {
                    new()
                    {
                        Source = "NativeValidator",
                        Accepted = true,
                        OwnUnitId = 601,
                        ProviderEmpireIndex = 1,
                        Masks = new List<EngineFlags>
                        {
                            new() { EnumType = "ArmyActionFailureFlags", MaskHex = "0x0", Names = Array.Empty<string>() }
                        },
                        Conditions = new EngineFlags { EnumType = "PathArmyActionConditionFlags", MaskHex = "0x2", Names = new[] { "WillEmbark" } },
                        CampPrice = new CampPlacementPriceDto
                        {
                            GameId = "g1", LoadId = "l1", Viewer = 1, Turn = 5, Frame = 100, Tile = 42, ArmyGuid = 501,
                            InstantMoneyCostExact = 12.5m, InstantInfluenceCostExact = 4m, InstantUnitCostExact = 0m
                        }
                    }
                };
                var res = new GameActionResultDto
                {
                    ActionId = "a1",
                    ActionType = "move_army",
                    Succeeded = true,
                    OutcomeKind = OrderOutcomeKind.Applied,
                    OrderType = "OrderMoveArmy",
                    OrderResponse = "Accepted",
                    PostOrderResponse = "OrderExecuted",
                    PostOrderResponseValue = 3,
                    EngineFailureFlags = flags,
                    ValidationReadings = readings,
                    VerificationMessage = "Moved army 501 to (12,3)."
                };

                var written = ledger.AppendOrderReceipt(
                    gameId: "g1",
                    loadId: "l1",
                    turn: 5,
                    beforeSandboxFrame: 100,
                    afterSandboxFrame: 101,
                    seat: 1,
                    toolOrCommand: "move_army",
                    inputSummary: "armyId=501,x=12,y=3,maxTurns=1",
                    result: res,
                    beforeViewSha256: beforeSha,
                    afterViewSha256: afterSha,
                    receiptId: "rcpt-001");

                // Mutate caller lists afterwards to ensure defensive cloning worked
                flags.Add("Mutated");
                readings.Clear();

                Assert(!HasUtf8Bom(ledger.ActionAuditPath), "action_audit.jsonl must not contain a UTF-8 BOM.");
                Assert(!HasUtf8Bom(ledger.ManifestPath), "receipt_manifest.sha256.json must not contain a UTF-8 BOM.");
                Assert(!Directory.EnumerateFiles(dir, "*.tmp").Any(), "No .tmp files should remain after atomic publish.");

                string line = File.ReadAllLines(ledger.ActionAuditPath).Single();
                var parsed = JsonSerializer.Deserialize<OrderReceiptRecord>(line)!;
                var json = JsonNode.Parse(line)!.AsObject();
                foreach (string field in new[]
                         {
                             "ReceiptId", "TimestampUtc", "GameId", "LoadId", "Turn", "BeforeSandboxFrame", "AfterSandboxFrame",
                             "Seat", "ToolOrCommand", "InputSummary", "NativeOrderType", "OrderResponse", "PostOrderResponse",
                             "PostOrderResponseValue", "EngineFailureFlags", "ValidationReadings", "OutcomeKind",
                             "VerificationMessage", "BeforeViewSha256", "AfterViewSha256", "RecordSha256"
                         })
                {
                    Assert(json.ContainsKey(field), $"action_audit.jsonl row missing required field '{field}'.");
                }

                Assert(parsed.ReceiptId == "rcpt-001" && parsed.GameId == "g1" && parsed.LoadId == "l1" &&
                       parsed.Turn == 5 && parsed.BeforeSandboxFrame == 100 && parsed.AfterSandboxFrame == 101 &&
                       parsed.Seat == 1 && parsed.ToolOrCommand == "move_army" &&
                       parsed.NativeOrderType == "OrderMoveArmy" && parsed.OrderResponse == "Accepted" &&
                       parsed.PostOrderResponse == "OrderExecuted" && parsed.PostOrderResponseValue == 3 &&
                       parsed.OutcomeKind == ReceiptOutcomeKinds.Applied &&
                       parsed.EngineFailureFlags!.SequenceEqual(new[] { "CannotMoveOnWater" }) &&
                       parsed.ValidationReadings!.Count == 1 &&
                       parsed.ValidationReadings[0].CampPrice!.InstantMoneyCostExact == 12.5m &&
                       parsed.BeforeViewSha256 == beforeSha && parsed.AfterViewSha256 == afterSha &&
                       parsed.RecordSha256 == written.RecordSha256,
                    "All 21 receipt fields must round-trip without mutation or loss.");

                var manifest = ledger.ReadManifest();
                Assert(manifest.TotalRecords == 1 &&
                       manifest.OutcomeCounts[ReceiptOutcomeKinds.Applied] == 1 &&
                       manifest.SeatCounts["1"] == 1 &&
                       manifest.ActionAuditPath == AtomicOrderReceiptLedger.ActionAuditFileName &&
                       manifest.ActionAuditSha256.Length == 64 &&
                       manifest.LastUpdatedUtc != default,
                    "Manifest metadata must match written record.");

                var integrity = AtomicOrderReceiptLedger.VerifyLedgerIntegrity(dir);
                Assert(integrity.IsValid && integrity.RecordCount == 1 && integrity.FailureReason == null,
                    $"Expected valid ledger integrity, got: {integrity.FailureReason}");
            }
            finally { Cleanup(dir); }
        });

        run("R48-2: Preview rejection, 4-seat end_turn receipts, and outcome classification counts", () =>
        {
            string dir = NewTempDir();
            try
            {
                var ledger = new AtomicOrderReceiptLedger(dir);
                ledger.AppendPreviewReceipt(
                    gameId: "g2", loadId: "l2", turn: 9,
                    beforeSandboxFrame: 200, afterSandboxFrame: 200, seat: 0,
                    toolOrCommand: "army_cursor_preview",
                    inputSummary: "armyId=11,cursor=StealTerritory,x=4,y=5",
                    verificationMessage: "Preview denied: NeedToDeclareWar",
                    engineFailureFlags: new List<string> { "NeedToDeclareWar" });

                for (int seat = 0; seat < 4; seat++)
                {
                    ledger.AppendOrderReceipt("g2", "l2", 9, 200 + seat, 201 + seat, seat, "end_turn", "summary=done",
                        new GameActionResultDto
                        {
                            ActionType = "end_turn",
                            OrderType = "OrderEmpireReady",
                            Succeeded = true,
                            OutcomeKind = OrderOutcomeKind.Applied,
                            OrderResponse = "ReadyPosted",
                            VerificationMessage = $"Seat {seat} barrier released."
                        });
                }

                ledger.AppendOrderReceipt("g2", "l2", 9, 205, 205, 2, "save_notes", "len=12",
                    new GameActionResultDto { OrderType = "EmpireMemoryScratchpad", OrderResponse = "NotGameOrder", Succeeded = true });
                ledger.AppendOrderReceipt("g2", "l2", 9, 205, 205, 3, "attack", "army=9,target=12",
                    new GameActionResultDto { OrderType = "OrderCreateBattle", OrderResponse = "TimeoutPendingVerification", IsTimeout = true, OutcomeKind = OrderOutcomeKind.PendingOrUnverified });
                ledger.AppendOrderReceipt("g2", "l2", 9, 205, 205, 1, "move_army", "army=5,x=1,y=1",
                    new GameActionResultDto { OrderType = "OrderMoveArmy", OrderResponse = "Invalid", Succeeded = false, OutcomeKind = OrderOutcomeKind.Failed });
                ledger.AppendOrderReceipt("g2", "l2", 9, 205, 206, 0, "city_queue", "op=add",
                    new GameActionResultDto { OrderType = "OrderQueueProduction", OrderResponse = "VerifiedQueueBatch", Succeeded = true, OutcomeKind = OrderOutcomeKind.Applied });

                var manifest = ledger.ReadManifest();
                Assert(manifest.TotalRecords == 9, $"Expected 9 records, got {manifest.TotalRecords}.");
                Assert(manifest.OutcomeCounts[ReceiptOutcomeKinds.PreviewRejected] == 1 &&
                       manifest.OutcomeCounts[ReceiptOutcomeKinds.TurnControl] == 4 &&
                       manifest.OutcomeCounts[ReceiptOutcomeKinds.NotGameOrder] == 1 &&
                       manifest.OutcomeCounts[ReceiptOutcomeKinds.PendingOrUnverified] == 1 &&
                       manifest.OutcomeCounts[ReceiptOutcomeKinds.Rejected] == 1 &&
                       manifest.OutcomeCounts[ReceiptOutcomeKinds.Applied] == 1,
                    "OutcomeCounts must accurately track all 6 canonical ReceiptOutcomeKinds.");
                Assert(manifest.SeatCounts["0"] == 3 && manifest.SeatCounts["1"] == 2 &&
                       manifest.SeatCounts["2"] == 2 && manifest.SeatCounts["3"] == 2,
                    "SeatCounts must track all 4 seats accurately.");
                Assert(AtomicOrderReceiptLedger.VerifyLedgerIntegrity(dir).IsValid, "Multi-outcome ledger must verify cleanly.");
            }
            finally { Cleanup(dir); }
        });

        run("R48-3: Concurrent multi-thread and multi-instance appends produce zero corruption or lost rows", () =>
        {
            string dir = NewTempDir();
            try
            {
                var ledgerA = new AtomicOrderReceiptLedger(dir);
                var ledgerB = new AtomicOrderReceiptLedger(dir);
                var tasks = new List<Task>();
                for (int seat = 0; seat < 4; seat++)
                {
                    int capturedSeat = seat;
                    tasks.Add(Task.Run(() =>
                    {
                        var target = capturedSeat % 2 == 0 ? ledgerA : ledgerB;
                        for (int i = 0; i < 20; i++)
                        {
                            target.AppendOrderReceipt("g-par", "l-par", 3, i, i + 1, capturedSeat,
                                "move_army", $"seat={capturedSeat},seq={i}",
                                new GameActionResultDto
                                {
                                    OrderType = "OrderMoveArmy",
                                    OrderResponse = "Accepted",
                                    Succeeded = true,
                                    OutcomeKind = OrderOutcomeKind.Applied
                                });
                        }
                    }));
                }
                Task.WaitAll(tasks.ToArray());

                Assert(!HasUtf8Bom(ledgerA.ActionAuditPath), "Concurrent action_audit.jsonl must have no BOM.");
                Assert(!HasUtf8Bom(ledgerA.ManifestPath), "Concurrent manifest must have no BOM.");
                Assert(!Directory.EnumerateFiles(dir, "*.tmp").Any(), "No stray .tmp files after concurrent writes.");

                var manifest = ledgerA.ReadManifest();
                Assert(manifest.TotalRecords == 80, $"Expected 80 records, got {manifest.TotalRecords}.");
                for (int seat = 0; seat < 4; seat++)
                    Assert(manifest.SeatCounts[seat.ToString()] == 20, $"Seat {seat} count mismatch.");

                var integrity = AtomicOrderReceiptLedger.VerifyLedgerIntegrity(dir);
                Assert(integrity.IsValid && integrity.RecordCount == 80, $"Concurrent ledger verification failed: {integrity.FailureReason}");
            }
            finally { Cleanup(dir); }
        });

        run("R48-4: SHA-256 tamper detection, BOM rejection, duplicate rejection, and resume safety", () =>
        {
            string dir = NewTempDir();
            try
            {
                var ledger = new AtomicOrderReceiptLedger(dir);
                ledger.AppendOrderReceipt("g-t", "l-t", 1, 10, 11, 0, "move_army", "ok",
                    new GameActionResultDto { OrderType = "OrderMoveArmy", OrderResponse = "Accepted", Succeeded = true, OutcomeKind = OrderOutcomeKind.Applied },
                    receiptId: "dup-id");

                // Duplicate ReceiptId must fail closed
                bool threwDup = false;
                try
                {
                    ledger.AppendOrderReceipt("g-t", "l-t", 1, 10, 11, 0, "move_army", "ok",
                        new GameActionResultDto { OrderType = "OrderMoveArmy", OrderResponse = "Accepted", Succeeded = true, OutcomeKind = OrderOutcomeKind.Applied },
                        receiptId: "dup-id");
                }
                catch (InvalidOperationException) { threwDup = true; }
                Assert(threwDup, "Duplicate ReceiptId must be rejected.");

                // Valid resume instance preserves state and appends cleanly
                var resumed = new AtomicOrderReceiptLedger(dir);
                resumed.AppendOrderReceipt("g-t", "l-t", 1, 11, 12, 1, "end_turn", "ready",
                    new GameActionResultDto { ActionType = "end_turn", OrderType = "OrderEmpireReady", Succeeded = true, OutcomeKind = OrderOutcomeKind.Applied });
                Assert(resumed.ReadManifest().TotalRecords == 2 && AtomicOrderReceiptLedger.VerifyLedgerIntegrity(dir).IsValid,
                    "Resumed ledger must preserve prior rows and remain valid.");

                string origAudit = File.ReadAllText(ledger.ActionAuditPath, new UTF8Encoding(false));
                string origManifest = File.ReadAllText(ledger.ManifestPath, new UTF8Encoding(false));

                // (a) Single-field tamper caught by file SHA-256
                string tampered = origAudit.Replace("\"Turn\":1", "\"Turn\":9", StringComparison.Ordinal);
                File.WriteAllText(ledger.ActionAuditPath, tampered, new UTF8Encoding(false));
                var fileTamper = AtomicOrderReceiptLedger.VerifyLedgerIntegrity(dir);
                Assert(!fileTamper.IsValid && fileTamper.FailureReason == "ActionAuditSha256Mismatch",
                    $"Expected ActionAuditSha256Mismatch, got {fileTamper.FailureReason}.");

                // (b) Even if attacker rewrites manifest ActionAuditSha256, per-record RecordSha256 catches tamper
                string newSha = Convert.ToHexString(SHA256.HashData(new UTF8Encoding(false).GetBytes(tampered)));
                var manifestObj = JsonNode.Parse(origManifest)!.AsObject();
                manifestObj["ActionAuditSha256"] = newSha;
                File.WriteAllText(ledger.ManifestPath, manifestObj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
                var recTamper = AtomicOrderReceiptLedger.VerifyLedgerIntegrity(dir);
                Assert(!recTamper.IsValid && recTamper.FailureReason == "RecordSha256MismatchAtLine:1",
                    $"Expected RecordSha256MismatchAtLine:1, got {recTamper.FailureReason}.");

                // (c) Constructing ledger on tampered file must throw instead of silently overwriting
                bool threwCorrupt = false;
                try { _ = new AtomicOrderReceiptLedger(dir); }
                catch (InvalidDataException) { threwCorrupt = true; }
                Assert(threwCorrupt, "Opening a tampered action_audit.jsonl must fail closed with InvalidDataException.");

                // (d) Manifest count mismatch caught
                File.WriteAllText(ledger.ActionAuditPath, origAudit, new UTF8Encoding(false));
                var badCountObj = JsonNode.Parse(origManifest)!.AsObject();
                badCountObj["TotalRecords"] = 99;
                File.WriteAllText(ledger.ManifestPath, badCountObj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
                var countCheck = AtomicOrderReceiptLedger.VerifyLedgerIntegrity(dir);
                Assert(!countCheck.IsValid && countCheck.FailureReason == "ManifestTotalRecordsMismatch",
                    $"Expected ManifestTotalRecordsMismatch, got {countCheck.FailureReason}.");

                // (e) UTF-8 BOM injection caught
                File.WriteAllText(ledger.ManifestPath, origManifest, new UTF8Encoding(false));
                byte[] bomPrefix = new byte[] { 0xEF, 0xBB, 0xBF };
                File.WriteAllBytes(ledger.ActionAuditPath, bomPrefix.Concat(new UTF8Encoding(false).GetBytes(origAudit)).ToArray());
                var bomCheck = AtomicOrderReceiptLedger.VerifyLedgerIntegrity(dir);
                Assert(!bomCheck.IsValid && bomCheck.FailureReason == "ActionAuditHasUtf8Bom",
                    $"Expected ActionAuditHasUtf8Bom, got {bomCheck.FailureReason}.");
            }
            finally { Cleanup(dir); }
        });

        run("R48-5: Secrets, bearer tokens, API keys, and raw prompts are never persisted", () =>
        {
            string dir = NewTempDir();
            try
            {
                var ledger = new AtomicOrderReceiptLedger(dir);
                var fixtureKey = "sk-" + new string('0', 20);
                var fixtureBearer = "eyJ" + new string('A', 17) + ".payload";
                ledger.AppendOrderReceipt("g-sec", "l-sec", 2, 10, 11, 0, "move_army",
                    "{\"api_key\":\"my-anthropic-secret-999\",\"token\":\"" + fixtureKey + "\"}",
                    new GameActionResultDto
                    {
                        OrderType = "OrderMoveArmy",
                        OrderResponse = "Accepted",
                        Succeeded = true,
                        OutcomeKind = OrderOutcomeKind.Applied,
                        VerificationMessage = "ok Bearer " + fixtureBearer + " # [SYSTEM PROMPT] hidden rules"
                    });

                string disk = File.ReadAllText(ledger.ActionAuditPath, new UTF8Encoding(false));
                foreach (string leak in new[]
                         {
                             "my-anthropic-secret-999",
                             fixtureKey,
                             fixtureBearer,
                             "hidden rules"
                         })
                {
                    Assert(!disk.Contains(leak, StringComparison.Ordinal), $"Sensitive value leaked to ledger: '{leak}'.");
                }
                Assert(disk.Contains("[REDACTED", StringComparison.Ordinal), "Expected explicit redaction markers.");
                Assert(AtomicOrderReceiptLedger.VerifyLedgerIntegrity(dir).IsValid, "Redacted ledger must still pass integrity verification.");
            }
            finally { Cleanup(dir); }
        });

        run("R48-6: BridgeApiClient captures 4-seat end_turn, valid land route, and rejected water route atomically", () =>
        {
            string dir = NewTempDir();
            try
            {
                using var http = new HttpClient(new StubReceiptBridgeHandler())
                {
                    BaseAddress = new Uri("http://127.0.0.1:18765")
                };
                var client = new BridgeApiClient(http);
                client.AttachReceiptLedger(dir);
                var ct = CancellationToken.None;

                for (int seat = 0; seat < 4; seat++)
                {
                    var req = new GameActionBatchRequest
                    {
                        ExpectedTurn = 22,
                        Commands = new List<GameActionCommandDto>
                        {
                            new() { ActionId = $"end-e{seat}", ActionType = "end_turn" }
                        }
                    };
                    var resp = client.ExecuteActionsAsync(seat, req, ct).GetAwaiter().GetResult();
                    Assert(resp.EmpireMarkedReady && resp.SucceededCount == 1, $"Seat {seat} end_turn should succeed.");
                }

                var landReq = new RoutePreviewRequestDto
                {
                    ArmyGuid = 1373, ExpectedOriginTileIndex = 6119, TargetTileIndex = 6118,
                    Options = new RouteOptions { MaxTurns = 5 }
                };
                var land = client.TryPreviewArmyRouteAsync(0, landReq, ct).GetAwaiter().GetResult();
                Assert(land != null && land.Succeeded && land.TotalSteps == 1, "Land route preview should succeed.");

                var waterReq = new RoutePreviewRequestDto
                {
                    ArmyGuid = 1373, ExpectedOriginTileIndex = 6119, TargetTileIndex = 6120,
                    Options = new RouteOptions { MaxTurns = 5 }
                };
                var water = client.TryPreviewArmyRouteAsync(0, waterReq, ct).GetAwaiter().GetResult();
                Assert(water != null && !water.Succeeded, "Water route preview should return failure DTO.");

                var integrity = AtomicOrderReceiptLedger.VerifyLedgerIntegrity(dir);
                Assert(integrity.IsValid, $"BridgeApiClient ledger invalid: {integrity.FailureReason}");
                var manifest = client.ReceiptLedger!.ReadManifest();
                Assert(manifest.TotalRecords == 6, $"Expected 6 records (4 end_turn + 2 route previews), got {manifest.TotalRecords}.");
                Assert(manifest.OutcomeCounts.GetValueOrDefault(ReceiptOutcomeKinds.TurnControl) == 4, "Expected 4 TurnControl receipts.");
                Assert(manifest.OutcomeCounts.GetValueOrDefault(ReceiptOutcomeKinds.NotGameOrder) == 1, "Expected 1 succeeded preview receipt.");
                Assert(manifest.OutcomeCounts.GetValueOrDefault(ReceiptOutcomeKinds.PreviewRejected) == 1, "Expected 1 rejected preview receipt.");
                Assert(manifest.SeatCounts["0"] == 3 && manifest.SeatCounts["1"] == 1 && manifest.SeatCounts["2"] == 1 && manifest.SeatCounts["3"] == 1,
                    "Expected exact per-seat receipt counts.");
            }
            finally { Cleanup(dir); }
        });
    }

    private sealed class StubReceiptBridgeHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri?.AbsolutePath ?? string.Empty;
            string body = request.Content != null ? await request.Content.ReadAsStringAsync(cancellationToken) : string.Empty;
            string payload;
            if (path.EndsWith("/actions", StringComparison.Ordinal))
            {
                int seat = int.Parse(path.Split('/')[4], System.Globalization.CultureInfo.InvariantCulture);
                payload = System.Text.Json.JsonSerializer.Serialize(new GameActionBatchResponse
                {
                    EmpireIndex = seat,
                    Turn = 22,
                    TotalCommands = 1,
                    SucceededCount = 1,
                    EmpireMarkedReady = true,
                    Results = new List<GameActionResultDto>
                    {
                        new()
                        {
                            ActionId = $"end-e{seat}",
                            ActionType = "end_turn",
                            OrderType = "OrderEmpireReady",
                            OrderResponse = "Valid",
                            PostOrderResponse = "Valid",
                            Succeeded = true,
                            OutcomeKind = OrderOutcomeKind.Applied
                        }
                    }
                });
            }
            else if (path.EndsWith("/route-preview", StringComparison.Ordinal))
            {
                var rq = System.Text.Json.JsonSerializer.Deserialize<RoutePreviewRequestDto>(body)!;
                bool isLand = rq.TargetTileIndex == 6118;
                payload = System.Text.Json.JsonSerializer.Serialize(new RoutePreviewResponseDto
                {
                    ViewerEmpireIndex = 0,
                    ArmyGuid = rq.ArmyGuid,
                    OriginTileIndex = rq.ExpectedOriginTileIndex,
                    TargetTileIndex = rq.TargetTileIndex,
                    Turn = 22,
                    Succeeded = isLand,
                    TotalSteps = isLand ? 1 : 0,
                    TurnsRequired = isLand ? 1 : null,
                    RequestStatus = isLand ? "Ok" : "Unavailable",
                    PathResultStatus = isLand ? "Success" : "Blocked",
                    AStarResultStatus = isLand ? "Success" : "Blocked",
                    Message = isLand ? "ok" : "Water tile unreachable."
                });
            }
            else
            {
                return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
            }
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(payload, new UTF8Encoding(false), "application/json")
            };
        }
    }
}
