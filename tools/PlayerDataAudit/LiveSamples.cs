using System.Net;
using System.Text.Json;

// Operator-only aggregate inspection. Never writes snapshots, never posts commands.
// Match the same seat, load and turn before adding any field observations.
internal static class LiveSamples
{
    internal static async Task<int> ReadAsync(int samples, int seconds, Action<JsonElement> add, BuildStamp expected)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        using var http = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        }) { BaseAddress = new Uri("http://127.0.0.1:18765/api/v1/"), Timeout = TimeSpan.FromSeconds(30) };
        async Task<JsonElement> Read(string path)
        {
            using var msg = await http.GetAsync(path, limit.Token);
            msg.EnsureSuccessStatusCode();
            using var body = JsonDocument.Parse(await msg.Content.ReadAsStreamAsync(limit.Token));
            return body.RootElement.Clone();
        }

        string? load = null, match = null;
        int turn = -1, total = 0;
        int accepted = 0;
        while (accepted < samples && !limit.IsCancellationRequested)
        {
            try
            {
                var header = await Read("game/overview?fresh=true");
                if (!header.GetProperty("IsInGame").GetBoolean() ||
                    header.GetProperty("PluginVersion").GetString() != ArenaRelease.Current ||
                    BuildStamp.Read(header) is not { } loaded || loaded.Bridge!=expected.Bridge ||
                    loaded.Contracts!=expected.Contracts || loaded.Simulation!=expected.Simulation)
                    throw new InvalidDataException($"Expected matching live modules and protocol {ArenaRelease.Current}.");
                int next = header.GetProperty("Turn").GetInt32();
                int seats = header.GetProperty("NumberOfMajorEmpires").GetInt32();
                string? game = header.GetProperty("GameId").GetString();
                string? instance = header.GetProperty("LoadId").GetString();
                if (string.IsNullOrWhiteSpace(instance) || string.IsNullOrWhiteSpace(game) ||
                    next < 0 || next < turn || seats <= 0 || seats != header.GetProperty("MajorEmpires").GetArrayLength())
                    throw new InvalidDataException("Missing or inconsistent match information.");
                if (load == null)
                {
                    match = game;
                    load = instance;
                    total = seats;
                    http.DefaultRequestHeaders.Add("X-Arena-Game", match);
                    http.DefaultRequestHeaders.Add("X-Arena-Session", load);
                }
                if (load != instance || match != game || total != seats) throw new InvalidDataException("The match changed.");
                if (turn != next)
                {
                    var batch = await Task.WhenAll(Enumerable.Range(0, seats)
                        .Select(id => Read($"empires/{id}/human-view?includeHexes=true&fresh=false")));
                    int frame = batch[0].GetProperty("Meta").GetProperty("SandboxFrame").GetInt32();
                    bool same = frame == header.GetProperty("SandboxFrame").GetInt32();
                    for (int i = 0; i < batch.Length; ++i)
                    {
                        var meta = batch[i].GetProperty("Meta");
                        if (meta.GetProperty("EmpireIndex").GetInt32() != i ||
                            meta.GetProperty("GameId").GetString() != match ||
                            meta.GetProperty("LoadId").GetString() != load ||
                            !RecordedGroups.HiddenSeed(meta) ||
                            meta.GetProperty("BridgeVersion").GetString() != ArenaRelease.Current ||
                            !batch[i].GetProperty("Map").GetProperty("HexTilesIncluded").GetBoolean() ||
                            batch[i].GetProperty("UnavailableSections").GetArrayLength() != 0 ||
                            batch[i].GetProperty("Economy").GetProperty("Resources").EnumerateArray()
                                .Any(x=>x.GetProperty("HaveGodAccess").GetBoolean()))
                            throw new InvalidDataException("Incomplete or unbound player observation.");
                        same &= meta.GetProperty("CapturedAtUtc").GetDateTimeOffset() == header.GetProperty("CapturedAtUtc").GetDateTimeOffset() &&
                                meta.GetProperty("Turn").GetInt32() == next &&
                                meta.GetProperty("SandboxFrame").GetInt32() == frame;
                    }
                    if (same)
                    {
                        foreach (var player in batch) add(player);
                        turn = next;
                        Console.WriteLine($"Sample {++accepted}/{samples}, T{turn}, verified seats={seats}.");
                    }
                }
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.ServiceUnavailable) { }
            catch (OperationCanceledException) when (limit.IsCancellationRequested) { break; }
            catch (OperationCanceledException) { /* Individual request timed out. Discard this batch. */ }
            if (accepted < samples)
            {
                try { await Task.Delay(1200, limit.Token); }
                catch (OperationCanceledException) when (limit.IsCancellationRequested) { break; }
            }
        }
        return accepted;
    }
}
