using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace HumankindArena.Orchestrator.Llm;

public sealed class AgyCliChatHandler : DelegatingHandler
{
    public static readonly HttpRequestOptionsKey<string> ExecutablePathOption =
        new("HumankindArena.AgyCli.ExecutablePath");

    public const string TtftHeader = "X-Agy-Ttft-Ms";
    private const string AgyHost = "agy-cli.local";

    private static readonly UTF8Encoding Utf8NoBom =
        new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    private static readonly string[] ClearedEnvVars =
    {
        "HUMANKIND_ARENA_API_KEY",
        "DEEPSEEK_API_KEY",
        "ARENA_XS_API_KEY",
        "OPENAI_API_KEY",
        "ANTHROPIC_API_KEY",
        "GEMINI_API_KEY",
        "GOOGLE_API_KEY"
    };

    public AgyCliChatHandler(HttpMessageHandler innerHandler) : base(innerHandler) { }

    public static HttpMessageHandler CreateDefaultHandler() =>
        new AgyCliChatHandler(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        });

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (request.RequestUri == null ||
            !request.RequestUri.Host.Equals(AgyHost, StringComparison.OrdinalIgnoreCase))
        {
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        if (request.Method != HttpMethod.Post ||
            !request.RequestUri.AbsolutePath.TrimEnd('/').EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            return JsonResponse(HttpStatusCode.NotFound, "{\"error\":{\"message\":\"Unsupported agy-cli endpoint.\"}}", null);
        }

        string bodyJson = request.Content != null
            ? await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)
            : string.Empty;
        if (!AgyCliProtocol.TryParseOpenAiRequest(bodyJson, out ParsedAgyRequest parsed, out string parseErr))
        {
            string escaped = JsonSerializer.Serialize(new { error = new { message = parseErr, type = "invalid_request" } });
            return JsonResponse(HttpStatusCode.BadRequest, escaped, null);
        }

        string? overrideExe = null;
        if (request.Options.TryGetValue(ExecutablePathOption, out string? optExe) && !string.IsNullOrWhiteSpace(optExe))
            overrideExe = optExe;
        string exePath = AgyCliProtocol.ResolveExecutablePath(overrideExe);

        string tempRoot = Path.GetTempPath();
        string cfgDir = Path.Combine(tempRoot, "hk_arena_agy_cfg");
        Directory.CreateDirectory(cfgDir);

        string callId = Guid.NewGuid().ToString("N");
        string jailDir = EnsureEmptyJailDir(tempRoot, callId);
        string settingsPath = Path.Combine(cfgDir, $"settings_{callId}.json");
        string schemaPath = Path.Combine(cfgDir, $"schema_{callId}.json");

        try
        {
            await File.WriteAllTextAsync(settingsPath, AgyCliProtocol.BuildSettingsJson(), Utf8NoBom, cancellationToken)
                .ConfigureAwait(false);
            string sentSchema=AgyCliProtocol.BuildJsonSchemaJson(parsed.ActiveToolNames, parsed.ParallelToolCalls);
            await File.WriteAllTextAsync(
                schemaPath,
                sentSchema,
                Utf8NoBom,
                cancellationToken).ConfigureAwait(false);

            string prompt = AgyCliProtocol.RenderPrompt(parsed);
            string stdinLine = AgyCliProtocol.BuildStdinNdjsonLine(prompt);

            var psi = new ProcessStartInfo(exePath)
            {
                WorkingDirectory = jailDir,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardInputEncoding = Utf8NoBom,
                StandardOutputEncoding = Utf8NoBom,
                StandardErrorEncoding = Utf8NoBom
            };
            psi.ArgumentList.Add("--no-server");
            psi.ArgumentList.Add("--disable-slash-commands");
            psi.ArgumentList.Add("--model");
            psi.ArgumentList.Add(parsed.Model);
            psi.ArgumentList.Add("--settings");
            psi.ArgumentList.Add(settingsPath);
            psi.ArgumentList.Add("--json-schema");
            psi.ArgumentList.Add(schemaPath);
            psi.ArgumentList.Add("--input-format");
            psi.ArgumentList.Add("stream-json");
            psi.ArgumentList.Add("--output-format");
            psi.ArgumentList.Add("stream-json");
            if (AgyCliProtocol.ShouldPassEffortFlag(parsed.Model, parsed.ReasoningEffort, out string effort))
            {
                psi.ArgumentList.Add("--effort");
                psi.ArgumentList.Add(effort);
            }
            foreach (string envName in ClearedEnvVars)
                psi.Environment.Remove(envName);

            using var proc = new Process { StartInfo = psi };
            if (!proc.Start())
                return JsonResponse(HttpStatusCode.BadGateway, "{\"error\":{\"message\":\"Failed to start AGY CLI process.\"}}", null);

            var sw = Stopwatch.StartNew();
            var outcome = new AgyStreamOutcome();
            using CancellationTokenRegistration killReg = cancellationToken.Register(() => TryKillProcessTree(proc));
            Task<string> stderrTask = proc.StandardError.ReadToEndAsync(CancellationToken.None);
            Task<bool> stdinTask = WriteAndCloseStdinAsync(proc.StandardInput, stdinLine, cancellationToken);

            bool parseFailure = false;
            while (true)
            {
                string? line = await proc.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line == null) break;
                try
                {
                    AgyCliProtocol.ApplyStreamJsonLine(line, outcome, sw.Elapsed.TotalMilliseconds);
                }
                catch (JsonException)
                {
                    parseFailure = true;
                    TryKillProcessTree(proc);
                    break;
                }
                if (outcome.ForbiddenStepDetected)
                {
                    TryKillProcessTree(proc);
                    break;
                }
            }

            if (outcome.ForbiddenStepDetected || parseFailure)
            {
                proc.WaitForExit(5000);
            }
            else
            {
                await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }

            // Drain stdin/stderr quietly without embedding raw stderr in error messages (prevents secret leaks).
            bool written=false;
            try { written=await stdinTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex) when (ex is TimeoutException or IOException or InvalidOperationException or OperationCanceledException)
            {
                Console.Error.WriteLine("[AgyCli] stdin drain ended: " + ex.GetType().Name);
            }
            try { await stderrTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex) when (ex is TimeoutException or IOException or InvalidOperationException)
            {
                Console.Error.WriteLine("[AgyCli] stderr drain ended: " + ex.GetType().Name);
            }

            if (parseFailure && !outcome.ForbiddenStepDetected)
            {
                return JsonResponse(
                    HttpStatusCode.BadGateway,
                    "{\"error\":{\"message\":\"AGY CLI emitted malformed stream-json line.\",\"type\":\"agy_cli_error\"}}",
                    outcome.TimeToFirstTokenMs);
            }

            if (!outcome.ForbiddenStepDetected && proc.ExitCode != 0)
            {
                return JsonResponse(
                    HttpStatusCode.BadGateway,
                    $"{{\"error\":{{\"message\":\"AGY CLI exited with code {proc.ExitCode}.\",\"type\":\"agy_cli_error\"}}}}",
                    outcome.TimeToFirstTokenMs);
            }
            if (!outcome.ForbiddenStepDetected && Directory.Exists(jailDir) && Directory.EnumerateFileSystemEntries(jailDir).Any())
            {
                return JsonResponse(
                    HttpStatusCode.BadGateway,
                    "{\"error\":{\"message\":\"AGY CLI wrote unexpected files into empty jail dir.\",\"type\":\"agy_cli_error\"}}",
                    outcome.TimeToFirstTokenMs);
            }

            if(!written)
                return JsonResponse(HttpStatusCode.BadGateway,
                    "{\"error\":{\"message\":\"AGY input delivery incomplete.\",\"type\":\"agy_cli_error\"}}",null);
            AgyCliProtocol.ValidateAndBuildOpenAiResponse(parsed, outcome, out int httpStatus, out string responseJson);
            if(httpStatus==200)
                request.Options.Set(AgyWriteReceipt.Option,AgyWriteReceipt.Capture(bodyJson,prompt,stdinLine,sentSchema));
            return JsonResponse((HttpStatusCode)httpStatus, responseJson, outcome.TimeToFirstTokenMs);
        }
        finally
        {
            TryDeleteTempFile(settingsPath);
            TryDeleteTempFile(schemaPath);
            TryDeleteTempDir(jailDir);
        }
    }

    private static string EnsureEmptyJailDir(string tempRoot, string callId)
    {
        string jailDir = Path.GetFullPath(Path.Combine(tempRoot, "hk_arena_agy_jails", $"jail_{callId}"));
        string jailCmp = jailDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string? runsDir = Environment.GetEnvironmentVariable("HK_ARENA_RUNS_DIR");
        if (!string.IsNullOrWhiteSpace(runsDir))
        {
            string fullRuns = Path.GetFullPath(runsDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (jailCmp.StartsWith(fullRuns, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("AGY CLI jail directory must reside outside HK_ARENA_RUNS_DIR.");
        }
        Directory.CreateDirectory(jailDir);
        if (Directory.EnumerateFileSystemEntries(jailDir).Any())
            throw new InvalidOperationException("AGY CLI empty jail directory is not empty: " + jailDir);
        return jailDir;
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json, double? ttftMs)
    {
        var msg = new HttpResponseMessage(status)
        {
            Content = new StringContent(json, Utf8NoBom, "application/json")
        };
        if (ttftMs.HasValue)
            msg.Headers.TryAddWithoutValidation(TtftHeader, ttftMs.Value.ToString("0.###", CultureInfo.InvariantCulture));
        return msg;
    }

    internal static async Task<bool> WriteAndCloseStdinAsync(StreamWriter stdin, string line, CancellationToken ct)
    {
        bool complete=false;
        try
        {
            await stdin.WriteAsync(line.AsMemory(), ct).ConfigureAwait(false);
            await stdin.FlushAsync(ct).ConfigureAwait(false);
            complete=true;
        }
        catch (Exception ex) when(ex is IOException or ObjectDisposedException)
        {
            Console.Error.WriteLine("[AgyCli] stdin closed early: " + ex.GetType().Name);
        }
        finally
        {
            try { stdin.Close(); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                complete=false;
                Console.Error.WriteLine("[AgyCli] stdin close ended: " + ex.GetType().Name);
            }
        }
        return complete;
    }

    private static void TryKillProcessTree(Process proc)
    {
        try
        {
            if (!proc.HasExited)
                proc.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            Console.Error.WriteLine("[AgyCli] kill skipped: " + ex.GetType().Name);
        }
    }

    private static void TryDeleteTempFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("[AgyCli] temp cleanup failed: " + ex.GetType().Name);
        }
    }

    private static void TryDeleteTempDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("[AgyCli] jail cleanup failed: " + ex.GetType().Name);
        }
    }
}
