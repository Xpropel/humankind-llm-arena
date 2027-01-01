using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal static class OpeningPayload313Tests
{
    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static EmpireCompleteHumanView Page(int seat, int cells)
    {
        var page = new EmpireCompleteHumanView
        {
            Meta = new()
            {
                GameId = "synthetic", LoadId = "one-load", BridgeVersion = "0.6.20",
                Turn = 9, SandboxFrame = 62, EmpireIndex = seat, EmpireGuid = (ulong)(90 + seat),
                NumberOfMajorEmpires = 4, WorldWidth = 32, WorldHeight = 16, WorldWrap = true,
                EmpireName = "Review <" + seat + "> \u03A9 \U0001F52D\n\"escaped\"",
                IsReady = false, IsAlive = true, CapturedAtUtc = DateTimeOffset.UnixEpoch.AddTicks(987654321),
                SeatObservationSequence = 7L + seat, ObservationSequence = 11L + seat
            },
            Economy = new()
            {
                FixedPointScale = 1000, MoneyStockRaw = -19825, MoneyStock = -19.825f, MoneyStockExact = -19.825m
            },
            Map = new()
            {
                HexTilesIncluded = cells != 0, TotalWorldTiles = 512,
                ExploredTileCount = cells, VisibleTileCount = cells / 2
            }
        };
        for (int i = 0; i < cells; i++)
            page.Map.ExploredHexTiles.Add(new()
            {
                TileIndex = i, Column = i % 32, Row = i / 32, Elevation = i % 4,
                TerrainType = "TerrainType_Forest", VisibilityState = i < cells / 2 ? "LiveVisible" : "ExploredFogged"
            });
        return page;
    }

    // The old array path is confined to bounded synthetic inputs.
    private static byte[] Legacy<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, PlayerArchiveJson.Write);
    private static byte[] OriginalGzip(byte[] raw)
    {
        using var file = new MemoryStream();
        using (var gzip = new GZipStream(file, CompressionLevel.Fastest))
            gzip.Write(raw, 0, raw.Length);
        return file.ToArray();
    }

    private static void CheckHashes(Dictionary<int, EmpireCompleteHumanView> pages)
    {
        var expected = pages.OrderBy(p => p.Key).Select(p => new
        {
            Seat = p.Key, Sha256 = Convert.ToHexString(SHA256.HashData(Legacy(p.Value)))
        }).ToArray();
        Require(JsonSerializer.Serialize(PlayerControlAudit.HashViews(pages)) == JsonSerializer.Serialize(expected),
            "Opening keys, order or uncompressed hashes changed.");
    }

    private static void InFolder(Action<string> test)
    {
        var directory = Directory.CreateTempSubdirectory("opening-payload-");
        try { test(directory.FullName); }
        finally { directory.Delete(recursive: true); }
    }

    private static void CheckFile<T>(string path, T value)
    {
        var raw = Legacy(value);
        MatchTelemetryRecorder.WriteGzipJson(path, value);
        byte[] stored = File.ReadAllBytes(path);
        Require(OriginalGzip(raw).AsSpan().SequenceEqual(stored), "Gzip bytes changed for a synthetic page.");
        using var source = new MemoryStream(stored);
        using var gzip = new GZipStream(source, CompressionMode.Decompress);
        using var plain = new MemoryStream();
        gzip.CopyTo(plain);
        Require(raw.AsSpan().SequenceEqual(plain.ToArray()), "The original player payload was not preserved.");
    }

    private static IEnumerable<string> FailingPage(Action inspectDraft)
    {
        for (int i = 0; i < 64; i++) yield return new string('x', 1024);
        inspectDraft();
        throw new InvalidDataException("Synthetic late read failure.");
    }

    internal static void Register(Action<string, Action> run)
    {
        const string tag = "R313OpeningPayload ";
        run(tag + "empty and noncontiguous seat digests retain the old wire order", () =>
        {
            CheckHashes(new());
            var pages = new Dictionary<int, EmpireCompleteHumanView> { [3] = Page(3, 512), [1] = Page(1, 0) };
            CheckHashes(pages);
            pages.Remove(1);
            CheckHashes(pages);
        });
        run(tag + "same-frame mutations are never served by an identity cache", () =>
        {
            var p = Page(2, 111);
            var pages = new Dictionary<int, EmpireCompleteHumanView> { [2] = p };
            string first = JsonSerializer.Serialize(PlayerControlAudit.HashViews(pages));
            p.Map.ExploredHexTiles[^1].TerrainType = "TerrainType_RockyField";
            CheckHashes(pages);
            Require(first != JsonSerializer.Serialize(PlayerControlAudit.HashViews(pages)), "A stale hash was reused.");
        });
        run(tag + "archive bytes survive replacement and the raw writer remains compatible", () => InFolder(folder =>
        {
            var path = Path.Combine(folder, "page.gz");
            CheckFile(path, Page(1, 0));
            var page = Page(1, 512);
            CheckFile(path, page);
            byte[] first = File.ReadAllBytes(path);
            MatchTelemetryRecorder.WriteGzipBytes(path, Legacy(page));
            Require(first.AsSpan().SequenceEqual(File.ReadAllBytes(path)), "The two writers produced different files.");
            Require(Directory.GetFileSystemEntries(folder).Length == 1, "An unpublished draft remained.");
        }));
        run(tag + "serialization failure leaves the previous file intact and removes the draft", () => InFolder(folder =>
        {
            var path = Path.Combine(folder, "page.gz");
            CheckFile(path, Page(3, 3));
            var first = File.ReadAllBytes(path);
            bool failed = false;
            // The previous array-first implementation had no sink during serialization.
            void Inspect() => Require(Directory.GetFiles(folder, "*.tmp").Length == 1 &&
                first.AsSpan().SequenceEqual(File.ReadAllBytes(path)), "Expected a staged stream and the previous page.");
            try { MatchTelemetryRecorder.WriteGzipJson(path, FailingPage(Inspect)); }
            catch (InvalidDataException e) when (e.Message == "Synthetic late read failure.") { failed = true; }
            Require(failed && first.AsSpan().SequenceEqual(File.ReadAllBytes(path)) &&
                Directory.GetFileSystemEntries(folder).Length == 1, "Failed write was hidden, published or left a draft.");
        }));
        run(tag + "parallel seat archives have independent writers and digests", () => InFolder(folder =>
        {
            var pages = Enumerable.Range(0, 4).ToDictionary(i => i, i => Page(i, 64 + i));
            Parallel.ForEach(pages, entry =>
            {
                CheckHashes(new() { [entry.Key] = entry.Value });
                CheckFile(Path.Combine(folder, $"seat-{entry.Key}.gz"), entry.Value);
            });
            CheckHashes(pages);
            Require(Directory.GetFileSystemEntries(folder).Length == pages.Count, "Unexpected archive file count.");
        }));
    }
}
