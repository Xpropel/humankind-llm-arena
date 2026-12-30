using System.IO.Compression;
using HumankindArena.WebDashboard;
using Microsoft.AspNetCore.ResponseCompression;

var builder = WebApplication.CreateBuilder(args);

static string? ReadCliOption(string[] cliArgs, params string[] names)
{
    for (int i = 0; i < cliArgs.Length; i++)
    {
        string arg = cliArgs[i];
        foreach (string name in names)
        {
            if (arg.Equals(name, StringComparison.OrdinalIgnoreCase) && i + 1 < cliArgs.Length)
                return cliArgs[i + 1];
            string prefix = name + "=";
            if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return arg[prefix.Length..];
        }
    }
    return null;
}

static string? NonBlank(string? value) =>
    string.IsNullOrWhiteSpace(value) ? null : value.Trim();

string runsRoot = NonBlank(ReadCliOption(args, "--runs", "--runs-dir"))
                  ?? NonBlank(Environment.GetEnvironmentVariable("HK_ARENA_RUNS_DIR"))
                  ?? Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "runs"));
string bridgeUrl = NonBlank(ReadCliOption(args, "--bridge-url", "--bridge"))
                   ?? NonBlank(Environment.GetEnvironmentVariable("HK_ARENA_BRIDGE_URL"))
                   ?? "http://127.0.0.1:18765";
string listenUrl = NonBlank(ReadCliOption(args, "--listen-url", "--web-url"))
                   ?? NonBlank(Environment.GetEnvironmentVariable("HK_ARENA_WEB_URL"))
                   ?? "http://127.0.0.1:18780";

if (!Uri.TryCreate(listenUrl,UriKind.Absolute,out var endpoint) || !endpoint.IsLoopback ||
    endpoint.Scheme!=Uri.UriSchemeHttp || endpoint.AbsolutePath!="/" || endpoint.UserInfo!="" ||
    endpoint.Fragment!="" || endpoint.Query!="" || listenUrl.Contains(';'))
    throw new InvalidOperationException("Use a single loopback URL for the operator dashboard.");
builder.WebHost.UseUrls(listenUrl);
builder.Logging.SetMinimumLevel(LogLevel.Warning);

builder.Services.AddResponseCompression(opts =>
{
    opts.EnableForHttps = true;
    opts.Providers.Add<GzipCompressionProvider>();
    opts.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(new[]
    {
        "application/json",
        "application/json; charset=utf-8",
        "text/javascript",
        "application/javascript",
        "text/css"
    });
});
builder.Services.Configure<GzipCompressionProviderOptions>(opts =>
{
    opts.Level = CompressionLevel.Fastest;
});

builder.Services.AddSingleton(_ => new LiveTelemetryService(runsRoot, bridgeUrl));
string? replaySpec = NonBlank(ReadCliOption(args, "--replays", "--replays-dir"))
                     ?? NonBlank(Environment.GetEnvironmentVariable("HK_ARENA_REPLAYS_DIR"));
string[] replayRoots = replaySpec != null
    ? WatchLibrary.ParseExtraRoots(replaySpec)
    : (Directory.Exists(Path.GetFullPath(Path.Combine(runsRoot, "..", "replays")))
        ? new[] { Path.GetFullPath(Path.Combine(runsRoot, "..", "replays")) }
        : Array.Empty<string>());
builder.Services.AddSingleton(_ => new WatchLibrary(runsRoot, replayRoots, bridgeUrl));

var app = builder.Build();

const string GlobalCspHeader =
    "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; font-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'; form-action 'none'";

static void ApplySecurityHeaders(HttpContext ctx, bool isApi)
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["Content-Security-Policy"] = GlobalCspHeader;
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    ctx.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
    if (isApi)
        ctx.Response.Headers.CacheControl = "private, no-store";
}

app.Use(async (ctx,next)=>{
    var request=ctx.Request;
    string host=request.Host.Host.Trim('[',']');
    if (ctx.Connection.RemoteIpAddress is not {} remote ||
        !System.Net.IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6?remote.MapToIPv4():remote) ||
        !(host.Equals("localhost",StringComparison.OrdinalIgnoreCase) ||
            System.Net.IPAddress.TryParse(host,out var ip) && System.Net.IPAddress.IsLoopback(ip)))
    {
        ctx.Response.StatusCode=403;
        return;
    }
    bool isApi=request.Path.StartsWithSegments("/api");
    ApplySecurityHeaders(ctx,isApi);
    if(isApi)
    {
        if(request.Headers["Sec-Fetch-Site"]=="cross-site" ||
           request.Headers.TryGetValue("Origin",out var origin) &&
           !string.Equals(origin,request.Scheme+"://"+request.Host,StringComparison.OrdinalIgnoreCase))
        {
            ctx.Response.StatusCode=403;
            return;
        }
        try
        {
            await next();
        }
        catch(OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
        {
            if(!ctx.Response.HasStarted)
                ctx.Response.StatusCode=499;
        }
        catch(Exception)
        {
            if(!ctx.Response.HasStarted)
            {
                ctx.Response.Clear();
                ApplySecurityHeaders(ctx,isApi:true);
                ctx.Response.StatusCode=StatusCodes.Status500InternalServerError;
                ctx.Response.ContentType="application/json; charset=utf-8";
                await ctx.Response.WriteAsJsonAsync(new { error = "Internal server error." },CancellationToken.None);
            }
        }
        return;
    }
    await next();
});
app.UseResponseCompression();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapWatch();

app.MapGet("/api/runs", (int? limit, LiveTelemetryService svc) =>
{
    return Results.Ok(svc.ListRuns(limit));
});

app.MapGet("/api/runs/{runId}/parity", (string runId, int? turn, int? seat, int? limit, LiveTelemetryService svc) =>
{
    if (!svc.TryBuildParityReport(runId, turn, seat, limit, out var payload, out var error, out int statusCode))
        return Results.Json(new { error }, statusCode: statusCode);
    return Results.Ok(payload);
});

app.MapGet("/api/compare", (string? runs, LiveTelemetryService svc) =>
{
    if (!svc.TryBuildRunsComparison(runs, out var payload, out var error, out int statusCode))
        return Results.Json(new { error }, statusCode: statusCode);
    return Results.Ok(payload);
});

static async Task HandleCsvExportAsync(
    string? run,
    string jsonlFileName,
    string exportSuffix,
    Func<LiveTelemetryService, string, string?, Stream, CancellationToken, Task> streamer,
    HttpContext ctx,
    LiveTelemetryService svc,
    CancellationToken ct)
{
    if (!svc.TryResolveExportRun(run, jsonlFileName, out var safeRunId, out var filePath, out var error, out int statusCode))
    {
        ctx.Response.StatusCode = statusCode;
        await ctx.Response.WriteAsJsonAsync(new { error }, ct);
        return;
    }
    string downloadName = System.Text.RegularExpressions.Regex.Replace(safeRunId!, @"[^A-Za-z0-9._-]", "_") + "_" + exportSuffix + ".csv";
    ctx.Response.StatusCode = 200;
    ctx.Response.ContentType = "text/csv; charset=utf-8";
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["Content-Disposition"] = $"attachment; filename=\"{downloadName}\"";
    await streamer(svc, safeRunId!, filePath, ctx.Response.Body, ct);
}

app.MapGet("/api/export/turns.csv", (string? run, HttpContext ctx, LiveTelemetryService svc, CancellationToken ct) =>
    HandleCsvExportAsync(run, "turn_metrics.jsonl", "turns",
        (s, id, path, body, token) => s.StreamTurnsCsvAsync(id, path, body, token), ctx, svc, ct));

app.MapGet("/api/export/llm-calls.csv", (string? run, HttpContext ctx, LiveTelemetryService svc, CancellationToken ct) =>
    HandleCsvExportAsync(run, "llm_calls.jsonl", "llm_calls",
        (s, id, path, body, token) => s.StreamLlmCallsCsvAsync(id, path, body, token), ctx, svc, ct));

app.MapGet("/api/export/tool-calls.csv", (string? run, HttpContext ctx, LiveTelemetryService svc, CancellationToken ct) =>
    HandleCsvExportAsync(run, "tool_calls.jsonl", "tool_calls",
        (s, id, path, body, token) => s.StreamToolCallsCsvAsync(id, path, body, token), ctx, svc, ct));

app.MapGet("/api/export/action-audit.csv", (string? run, HttpContext ctx, LiveTelemetryService svc, CancellationToken ct) =>
    HandleCsvExportAsync(run, "tool_calls.jsonl", "action_audit",
        (s, id, path, body, token) => s.StreamActionAuditCsvAsync(id, path, body, token), ctx, svc, ct));

app.MapGet("/api/dashboard", async (string? runId, string? lite, LiveTelemetryService svc, CancellationToken ct) =>
{
    bool isLite = string.Equals(lite, "1", StringComparison.OrdinalIgnoreCase)
                  || string.Equals(lite, "true", StringComparison.OrdinalIgnoreCase);
    var snap = await svc.BuildDashboardSnapshotAsync(runId, isLite, ct);
    return snap != null ? Results.Ok(snap) : Results.NotFound(new { error = "No run found." });
});

app.MapGet("/api/telegrams", (string? runId, LiveTelemetryService svc) =>
{
    var data = svc.GetTelegramsSnapshot(runId);
    return data != null ? Results.Ok(data) : Results.NotFound(new { error = "No run found." });
});

app.MapGet("/api/feedbacks", (string? runId, LiveTelemetryService svc) =>
{
    var data = svc.GetFeedbacksSnapshot(runId);
    return data != null ? Results.Ok(data) : Results.NotFound(new { error = "No run found." });
});

app.MapGet("/api/turn-history", (string? runId, LiveTelemetryService svc) =>
{
    var data = svc.GetTurnHistorySnapshot(runId);
    return data != null ? Results.Ok(data) : Results.NotFound(new { error = "No run found." });
});

app.MapGet("/api/map", (string? runId, LiveTelemetryService svc) =>
{
    string? rawJson = svc.GetLatestWorldMapJson(runId);
    return rawJson != null
        ? Results.Content(rawJson, "application/json; charset=utf-8")
        : Results.NotFound(new { error = "World map not yet archived for this run." });
});

app.MapGet("/api/timeline", (string? runId, int? afterTurn, LiveTelemetryService svc) =>
{
    if (afterTurn.HasValue && afterTurn.Value < 0)
        return Results.BadRequest(new { error = "afterTurn must be non-negative." });
    string? rawJson = svc.GetTimelineJson(runId, afterTurn.HasValue ? afterTurn.Value : 0);
    return rawJson != null
        ? Results.Content(rawJson, "application/json; charset=utf-8")
        : Results.NotFound(new { error = "Timeline archive not found for this run." });
});

app.MapGet("/api/analytics", (string? runId, LiveTelemetryService svc) =>
{
    string? rawJson = svc.GetAnalyticsJson(runId);
    return rawJson != null
        ? Results.Content(rawJson, "application/json; charset=utf-8")
        : Results.NotFound(new { error = "Analytics archive not found for this run." });
});

app.MapGet("/api/empire-brain", (string? runId, int? empireIndex, LiveTelemetryService svc) =>
{
    if (!empireIndex.HasValue || empireIndex.Value is < 0 or >= 10)
        return Results.BadRequest(new { error = "A valid empireIndex (0..9) is required." });
    var brain = svc.GetEmpireBrainSnapshot(runId, empireIndex.Value);
    return brain != null ? Results.Ok(brain) : Results.NotFound(new { error = "Empire brain not found." });
});

Console.WriteLine($"[HumankindArena.WebDashboard] Live Spectator Web Server listening on {listenUrl}");
Console.WriteLine($"[HumankindArena.WebDashboard] Tailing runs directory: {runsRoot}");
app.Run();
