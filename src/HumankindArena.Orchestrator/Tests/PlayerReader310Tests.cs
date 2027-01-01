using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal static class PlayerReader310Tests
{
    private const string Media = "application/json; charset=utf-8";
    private const string Label = "Málaga \u03A9 \U0001F52D";
    private const string Game = "synthetic-world";
    private const string Load = "synthetic-load";
    private const int Turn = 7, Width = 32, Height = 16;
    private static readonly DateTimeOffset Clock = DateTimeOffset.UnixEpoch.AddTicks(739123456);
    private static readonly JsonSerializerOptions Legacy = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new TelegramWire() }
    };

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Reject<T>(Action attempt) where T : Exception
    {
        try { attempt(); }
        catch (Exception ex) when (ex is T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }

    private static GameOverviewDto Overview() => new()
    {
        GameId = Game, LoadId = Load, Turn = Turn, IsInGame = true, PluginVersion = "0.6.20",
        NumberOfMajorEmpires = 4, WorldWidth = Width, WorldHeight = Height,
        SandboxFrame = 42, CapturedAtUtc = Clock
    };

    private static EmpireCompleteHumanView Page(int cells = 4)
    {
        var page = new EmpireCompleteHumanView
        {
            Meta = new()
            {
                GameId = Game, LoadId = Load, Turn = Turn, EmpireIndex = 0, EmpireGuid = 819,
                EmpireName = Label, IsAlive = true, IsReady = false, BridgeVersion = "0.6.20",
                SandboxFrame = 42, CapturedAtUtc = Clock, ObservationSequence = 711, SeatObservationSequence = 18,
                NumberOfMajorEmpires = 4, WorldWidth = Width, WorldHeight = Height,
                KnownFameStandings = [new() { EmpireIndex = 0, IsSelf = true, IsAlive = true }]
            },
            Economy = new()
            {
                MoneyStock = 123.875f, MoneyStockExact = 123.875m, MoneyStockRaw = 123875,
                InfluenceStock = 17.321f, InfluenceStockExact = 17.321m, InfluenceStockRaw = 17321, FixedPointScale = 1000
            },
            Map = new()
            {
                HexTilesIncluded = cells > 0, TotalWorldTiles = Width * Height,
                ExploredTileCount = cells, VisibleTileCount = Math.Max(0, cells - 1)
            },
            IncomingTelegrams =
            [
                new()
                {
                    TelegramId = 5, Turn = Turn, CreatedAtUtc = Clock, MailboxEmpireIndex = 0,
                    MailboxLoadId = Load, SenderEmpireIndex = 0, RecipientEmpireIndex = -1,
                    IsPublicBroadcast = true, Message = Label
                }
            ]
        };
        for (int i = 0; i < cells; i++)
        {
            page.Map.ExploredHexTiles.Add(new()
            {
                TileIndex = i, Column = i % Width, Row = i / Width, TerrainType = "Plain",
                VisibilityState = i == cells - 1 ? "ExploredFogged" : "LiveVisible",
                BattleUnitIndex = -1, BorderDistance = -1, Elevation = i % 5
            });
        }
        return page;
    }

    // Force real multibyte input and an unusual property case on the wire.
    private static string Json(EmpireCompleteHumanView page) =>
        JsonSerializer.Serialize(page, PlayerArchiveJson.Write)
            .Replace(JsonSerializer.Serialize(Label), "\"" + Label + "\"", StringComparison.Ordinal)
            .Replace("\"Meta\":", "\"mEtA\":", StringComparison.Ordinal);

    private static ByteArrayContent Body(byte[] bytes, string? media)
    {
        var body = new ByteArrayContent(bytes);
        if (media != null)
            Check(body.Headers.TryAddWithoutValidation("Content-Type", media), "Missing synthetic content type.");
        return body;
    }

    private sealed class Wire(Func<int, HttpResponseMessage> respond, bool hexes, bool fresh) : HttpMessageHandler
    {
        internal int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string path = "/api/v1/empires/0/human-view?includeHexes=" + (hexes ? "true" : "false") +
                "&fresh=" + (fresh ? "true" : "false");
            Check(request.Method == HttpMethod.Get && request.RequestUri?.PathAndQuery == path &&
                request.Headers.GetValues("X-Arena-Game").Single() == Game &&
                request.Headers.GetValues("X-Arena-Session").Single() == Load,
                "The request changed scope or method.");
            Check(++Calls <= 2, "Unexpected extra read.");
            token.ThrowIfCancellationRequested();
            return Task.FromResult(respond(Calls));
        }
    }

    // Fail while buffering the body, after a successful status. No timers or sockets.
    private sealed class Interrupted(CancellationTokenSource? caller) : HttpContent
    {
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            caller?.Cancel();
            return Task.FromCanceled(caller?.Token ?? new CancellationToken(canceled: true));
        }
    }

    private static BridgeApiClient Client(Wire wire, int limit = 4 * 1024 * 1024)
    {
        var client = new BridgeApiClient(new HttpClient(wire)
        {
            BaseAddress = new Uri("http://player.invalid/"), MaxResponseContentBufferSize = limit
        });
        client.BindLiveMatch(Overview());
        client.BindPlayerTurn(Turn);
        return client;
    }

    private static HttpResponseMessage Ok(byte[] bytes, string? media = Media) =>
        new(HttpStatusCode.OK) { Content = Body(bytes, media) };

    private static EmpireCompleteHumanView Read(byte[] bytes, string? media = Media, bool hexes = true,
        bool probe = false, bool refresh = false)
    {
        var wire = new Wire(_ => Ok(bytes, media), hexes, refresh);
        using var client = Client(wire);
        try
        {
            var task = probe ? client.ReadReplySeatAsync(0, Turn, default) :
                refresh ? client.ReadToolRefreshAsync(0, hexes, default, Page()) :
                client.GetEmpireHumanViewAsync(0, hexes, false, default);
            return task.GetAwaiter().GetResult() ?? throw new InvalidOperationException("Expected a decoded player page.");
        }
        finally { Check(wire.Calls == 1 && client.ReadErrorCount == 0, "Unexpected retry or transport error."); }
    }

    private static void Equivalent(EmpireCompleteHumanView expected, EmpireCompleteHumanView actual)
    {
        var before = JsonSerializer.SerializeToUtf8Bytes(expected, PlayerArchiveJson.Write);
        var after = JsonSerializer.SerializeToUtf8Bytes(actual, PlayerArchiveJson.Write);
        Check(before.AsSpan().SequenceEqual(after) && SHA256.HashData(before).AsSpan().SequenceEqual(SHA256.HashData(after)),
            "Recorded page bytes or digest changed.");
    }

    internal static void Register(Action<string, Action> run)
    {
        run("R310 player reader accepts only one explicit UTF-8 JSON type on complete player requests", () =>
        {
            foreach (var type in new[] { Media, "APPLICATION/JSON; CHARSET=UTF-8", "application/json;charset=\"utf-8\"" })
            {
                using var body = Body([], type);
                Check(BridgeApiClient.CanReadPlayerUtf8(body, true, false) &&
                    !BridgeApiClient.CanReadPlayerUtf8(body, false, false) &&
                    !BridgeApiClient.CanReadPlayerUtf8(body, true, true) &&
                    !BridgeApiClient.CanReadPlayerUtf8(body, false, true), "Incorrect full-page policy.");
            }
            foreach (var type in new string?[] { null, "application/json", "text/plain; charset=utf-8",
                "application/problem+json; charset=utf-8", "application/json; charset=utf-16",
                "application/json; charset=utf8", Media + "; version=1", Media + "; charset=utf-8", "bad-type" })
            {
                using var body = Body([], type);
                Check(!BridgeApiClient.CanReadPlayerUtf8(body, true, false), "Ambiguous metadata used direct decoding.");
            }
            using var repeated = Body([], Media);
            Check(repeated.Headers.TryAddWithoutValidation("Content-Type", Media) &&
                !BridgeApiClient.CanReadPlayerUtf8(repeated, true, false), "Duplicate media type was accepted.");
            using var encoded = Body([], Media);
            encoded.Headers.ContentEncoding.Add("gzip");
            Check(!BridgeApiClient.CanReadPlayerUtf8(encoded, true, false), "Unconsumed content coding was ignored.");
        });

        run("R310 player reader preserves raw Unicode, numeric precision, viewer clocks and archive bytes", () =>
        {
            var page = Page();
            string text = Json(page);
            var bytes = Encoding.UTF8.GetBytes(text);
            Check(text.Contains(Label, StringComparison.Ordinal) && bytes.Length > text.Length &&
                BridgeApiClient.PlainPlayerUtf8(bytes), "The fixture did not supply literal Unicode.");
            var fromText = JsonSerializer.Deserialize<EmpireCompleteHumanView>(text, Legacy)!;
            var actual = Read(bytes);
            Equivalent(page, actual);
            Equivalent(fromText, actual);
            Equivalent(actual, Read(bytes, refresh: true));
            Check(actual.Meta.EmpireName == Label && actual.IncomingTelegrams.Single().Message == Label &&
                actual.Meta.EmpireGuid == 819 && actual.Meta.SeatObservationSequence == 18 &&
                actual.Meta.ObservationSequence == 711 && actual.Economy.MoneyStockRaw == 123875 &&
                actual.Economy.InfluenceStockExact == 17.321m && actual.Map.ExploredHexTiles[^1].MovementCost is null &&
                PlayerFrameBatch.SameCapture(Overview(), [0], [actual]), "The bound observation changed.");
            var overview = Overview();
            overview.CapturedAtUtc = Clock.AddTicks(1);
            Check(!PlayerFrameBatch.SameCapture(overview, [0], [actual]), "A different capture was merged.");
        });

        run("R310 player reader preserves legacy media, BOM detection and UTF-8 replacement behavior", () =>
        {
            string text = Json(Page());
            var bytes = Encoding.UTF8.GetBytes(text);
            var expected = Read(bytes);
            foreach (var media in new string?[] { null, "application/json", "text/plain; charset=utf-8",
                "application/json; charset=\"UTF-8\"" })
                Equivalent(expected, Read(bytes, media));
            byte[] marked = [.. Encoding.UTF8.GetPreamble(), .. bytes];
            Check(!BridgeApiClient.PlainPlayerUtf8(marked), "The byte parser received a UTF-8 signature.");
            Equivalent(expected, Read(marked));
            var utf16 = Encoding.Unicode.GetBytes(text);
            Equivalent(expected, Read(utf16, "application/json; charset=utf-16"));
            Equivalent(expected, Read([.. Encoding.Unicode.GetPreamble(), .. utf16], null));
            int offset = bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Label));
            Check(offset >= 0, "Missing raw text marker.");
            bytes[offset] = 0xFF;
            Check(!BridgeApiClient.PlainPlayerUtf8(bytes), "Malformed UTF-8 bypassed the legacy text reader.");
            var replaced = Read(bytes, "text/plain; charset=utf-8");
            Check(replaced.Meta.EmpireName.StartsWith('\uFFFD'), "Replacement marker missing from legacy decoding.");
            Equivalent(replaced, Read(bytes));
        });

        run("R310 player reader still checks the raw identity of compact reply probes", () =>
        {
            var compact = Page(0);
            string text = Json(compact);
            var bytes = Encoding.UTF8.GetBytes(text);
            Equivalent(compact, Read(bytes, hexes: false));
            Equivalent(compact, Read(bytes, hexes: false, probe: true));
            Reject<InvalidDataException>(() => Read(bytes));
            foreach (var bad in new[]
            {
                text.Replace("\"SandboxFrame\":42,", "", StringComparison.Ordinal),
                text.Replace("\"SandboxFrame\":42", "\"SandboxFrame\":42,\"sandboxframe\":42", StringComparison.Ordinal),
                text.Replace("\"IsAlive\":true,", "", StringComparison.Ordinal)
            })
            {
                Check(bad != text, "The compact identity control did not alter the wire.");
                Reject<InvalidDataException>(() => Read(Encoding.UTF8.GetBytes(bad), hexes: false, probe: true));
            }
        });

        run("R310 player reader rejects malformed JSON and preserves the strict mailbox converter", () =>
        {
            string text = Json(Page());
            var bytes = Encoding.UTF8.GetBytes(text);
            Reject<JsonException>(() => Read(bytes[..^1], refresh: true));
            Reject<JsonException>(() => Read([.. bytes, .. bytes]));
            Reject<InvalidDataException>(() => Read("null"u8.ToArray()));
            // Removing the zero sender would otherwise leave the same DTO default.
            foreach (var value in new[] { "", "\"SenderEmpireIndex\":0,\"senderempireindex\":0," })
            {
                string bad = text.Replace("\"SenderEmpireIndex\":0,", value, StringComparison.Ordinal);
                Check(bad != text, "Missing synthetic sender.");
                Reject<JsonException>(() => Read(Encoding.UTF8.GetBytes(bad)));
            }
        });

        run("R310 player reader rejects other owners, other loads and unsafe full maps", () =>
        {
            foreach (var change in new Action<EmpireCompleteHumanView>[]
            {
                p => p.Meta.GameId = "another-game", p => p.Meta.LoadId = "another-load",
                p => p.Meta.EmpireIndex = 1, p => p.Meta.WorldSeed = 15,
                p => p.Map.ExploredHexTiles[0].VisibilityState = "GodOmniscient",
                p => p.Map.ExploredHexTiles[^1].VisibleArmyGuid = 8,
                p => p.Map.ExploredHexTiles.RemoveAt(0), p => p.Map.VisibleTileCount++,
                p => p.IncomingTelegrams[0].MailboxLoadId = "other"
            })
            {
                var page = Page();
                change(page);
                var bytes = Encoding.UTF8.GetBytes(Json(page));
                Reject<InvalidDataException>(() => Read(bytes, refresh: true));
                Reject<InvalidDataException>(() => Read(bytes, "text/plain; charset=utf-8"));
            }
        });

        run("R310 player reader ignores error bodies and retries only one busy fresh read", () =>
        {
            var bytes = Encoding.UTF8.GetBytes(Json(Page()));
            foreach (var (code, fresh, probe, attempts) in new[]
            {
                (HttpStatusCode.Forbidden, true, false, 1), (HttpStatusCode.Conflict, false, true, 1),
                (HttpStatusCode.ServiceUnavailable, false, false, 1), (HttpStatusCode.ServiceUnavailable, true, false, 2)
            })
            {
                var wire = new Wire(_ => new HttpResponseMessage(code) { Content = Body([0x7B], Media) }, !probe, fresh);
                using var client = Client(wire);
                if (probe) Reject<InvalidDataException>(() => client.ReadReplySeatAsync(0, Turn, default).GetAwaiter().GetResult());
                else Check(client.GetEmpireHumanViewAsync(0, true, fresh, default).GetAwaiter().GetResult() == null,
                    "An error body became a usable player page.");
                Check(wire.Calls == attempts && client.ReadErrorCount == 0, "HTTP retry policy changed.");
            }
            var busy = new Wire(i => i == 1 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Ok(bytes), true, true);
            using var bridge = Client(busy);
            var result = bridge.GetEmpireHumanViewAsync(0, true, true, default).GetAwaiter().GetResult();
            Check(busy.Calls == 2 && result?.Meta.SeatObservationSequence == 18, "Busy recovery lost the second response.");
        });

        run("R310 player reader distinguishes a body timeout from caller cancellation without retries", () =>
        {
            foreach (bool external in new[] { false, true })
            {
                using var cts = new CancellationTokenSource();
                var wire = new Wire(_ => new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new Interrupted(external ? cts : null) }, true, true);
                using var bridge = Client(wire);
                EmpireCompleteHumanView? Attempt() =>
                    bridge.GetEmpireHumanViewAsync(0, true, true, cts.Token).GetAwaiter().GetResult();
                if (external)
                {
                    Reject<OperationCanceledException>(() => Attempt());
                    Check(cts.IsCancellationRequested && bridge.ReadErrorCount == 0, "Caller cancellation became a timeout.");
                }
                else Check(Attempt() == null && !cts.IsCancellationRequested && bridge.ReadErrorCount == 1 &&
                    bridge.LastReadError?.StartsWith("ReadPlayerViewAsync.Timeout:", StringComparison.Ordinal) == true,
                    "Transport cancellation did not follow the existing timeout path.");
                Check(wire.Calls == 1, "An interrupted body triggered another request.");
            }
        });

        run("R310 player reader keeps the client buffer limit and stable multi-block action page digest", () =>
        {
            var page = Page(Width * Height);
            byte[] bytes = Encoding.UTF8.GetBytes(Json(page));
            Check(bytes.Length > 128 * 1024, "The map no longer spans multiple buffers.");
            var wire = new Wire(_ => Ok(bytes), true, false);
            using var bounded = Client(wire, 4096);
            Check(bounded.GetEmpireHumanViewAsync(0, true, false, default).GetAwaiter().GetResult() == null &&
                bounded.ReadErrorCount == 1 && wire.Calls == 1, "The HTTP response buffer cap was bypassed.");
            var legacy = Read(bytes, "text/plain; charset=utf-8");
            var actual = Read(bytes);
            Equivalent(page, actual);
            Equivalent(legacy, actual);
            Equivalent(actual, Read(bytes));
            var last = actual.Map.ExploredHexTiles[^1];
            Check(actual.Map.ExploredHexTiles.Count == Width * Height && last.TileIndex == Width * Height - 1 &&
                last.Column == Width - 1 && last.Row == Height - 1 && last.VisibilityState == "ExploredFogged",
                "The last visible data in the large player page changed.");
        });
    }
}
