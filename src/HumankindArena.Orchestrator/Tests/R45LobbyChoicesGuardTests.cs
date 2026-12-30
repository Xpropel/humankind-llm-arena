using System.Net;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal static class R45LobbyChoicesGuardTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static LobbyChoicesSnapshotDto BuildSampleSnapshot() => new()
    {
        PluginVersion = ArenaRelease.Current,
        Modules = new BridgeModulesDto { Bridge = "b", Contracts = "c", Simulation = "s" },
        Options = new List<LobbyOptionChoiceDto>
        {
            new()
            {
                Name = LobbyChoicesValidator.OptionSlotCount,
                Current = "4",
                IsCoreOption = true,
                Values = new List<LobbyOptionValueDto>
                {
                    new() { Value = "2", Visibility = "Visible" },
                    new() { Value = "4", Visibility = "Visible" },
                    new() { Value = "10", Visibility = "Hidden" }
                }
            },
            new()
            {
                Name = LobbyChoicesValidator.OptionGameSpeed,
                Current = "Normal",
                IsCoreOption = true,
                Values = new List<LobbyOptionValueDto>
                {
                    new() { Value = "Blitz", Visibility = "Visible" },
                    new() { Value = "Fast", Visibility = "Visible" },
                    new() { Value = "Normal", Visibility = "Visible" },
                    new() { Value = "Slow", Visibility = "Disabled" }
                }
            },
            new()
            {
                Name = LobbyChoicesValidator.OptionWorldSize,
                Current = "Normal",
                IsCoreOption = true,
                Values = new List<LobbyOptionValueDto>
                {
                    new() { Value = "Small", Visibility = "Visible" },
                    new() { Value = "Normal", Visibility = "Visible" },
                    new() { Value = "Huge", Visibility = "Locked" }
                }
            },
            new()
            {
                Name = LobbyChoicesValidator.OptionDifficulty,
                Current = "Nation",
                IsCoreOption = true,
                Values = new List<LobbyOptionValueDto>
                {
                    new() { Value = "Town", Visibility = "Visible" },
                    new() { Value = "Nation", Visibility = "Visible" }
                }
            },
            new()
            {
                Name = LobbyChoicesValidator.OptionEndGameConditions,
                Current = "EndGameDefinition_Default",
                IsCoreOption = true,
                Values = new List<LobbyOptionValueDto>
                {
                    new() { Value = "EndGameDefinition_Default", Visibility = "Visible" },
                    new() { Value = "EndGameDefinition_LastHumanStanding", Visibility = "Visible" },
                    new() { Value = "EndGameDefinition_HiddenMode", Visibility = "Visible, Hidden" }
                }
            },
            new()
            {
                Name = "GameOption_MapShape",
                Current = "Continents",
                IsCoreOption = false,
                Values = new List<LobbyOptionValueDto>
                {
                    new() { Value = "Continents", Visibility = "Visible" },
                    new() { Value = "Pangaea", Visibility = "Visible" },
                    new() { Value = "DebugFlat", Visibility = "Hidden" }
                }
            },
            new()
            {
                Name = "GameOption_MenuNullVisibility",
                Current = "Enabled",
                IsCoreOption = false,
                Values = new List<LobbyOptionValueDto>
                {
                    new() { Value = "Enabled", Visibility = null },
                    new() { Value = "Off", Visibility = null }
                }
            }
        }
    };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }

    internal static void Register(Action<string, Action> run)
    {
        run("R45.1: Valid core choices and omitted fields pass cleanly", () =>
        {
            var snapshot = BuildSampleSnapshot();
            var validCore = new SessionNewGameRequest
            {
                SlotCount = 4,
                GameSpeed = "Fast",
                WorldSize = "Small",
                Difficulty = "Nation",
                EndGameConditions = "EndGameDefinition_LastHumanStanding"
            };
            var res = LobbyChoicesValidator.ValidateRequest(validCore, snapshot);
            Assert(res.IsValid && res.Errors.Count == 0,
                $"Expected valid core choices to pass, got: {res.FormatSummary()}");

            var omitted = new SessionNewGameRequest { RequireIdleMenu = true, EnableAllAi = true };
            var omittedWithSnap = LobbyChoicesValidator.ValidateRequest(omitted, snapshot);
            var omittedNoSnap = LobbyChoicesValidator.ValidateRequest(omitted, null);
            Assert(omittedWithSnap.IsValid && omittedNoSnap.IsValid,
                "Omitted/null new-game override fields must pass cleanly with or without a lobby snapshot.");

            var overrideWithoutSnap = new SessionNewGameRequest { EndGameConditions = "EndGameDefinition_Default" };
            var failClosed = LobbyChoicesValidator.ValidateRequest(overrideWithoutSnap, null);
            Assert(!failClosed.IsValid && failClosed.FormatSummary().Contains("unavailable", StringComparison.OrdinalIgnoreCase),
                "Explicit override with null lobby snapshot must fail closed.");
        });

        run("R45.2: Invalid EndGameConditions='GameScore' is rejected listing native visible values", () =>
        {
            var snapshot = BuildSampleSnapshot();
            var req = new SessionNewGameRequest { EndGameConditions = "GameScore" };
            var res = LobbyChoicesValidator.ValidateRequest(req, snapshot);
            string summary = res.FormatSummary();
            Assert(!res.IsValid, "EndGameConditions='GameScore' must be rejected.");
            Assert(summary.Contains("GameScore", StringComparison.Ordinal) &&
                   summary.Contains("EndGameDefinition_Default", StringComparison.Ordinal) &&
                   summary.Contains("EndGameDefinition_LastHumanStanding", StringComparison.Ordinal) &&
                   !summary.Contains("EndGameDefinition_HiddenMode", StringComparison.Ordinal),
                $"Rejection must list valid native visible values without hidden ones, got: {summary}");
        });

        run("R45.3: Hidden, disabled, locked, and compound-hidden states are rejected", () =>
        {
            var snapshot = BuildSampleSnapshot();
            foreach (var badReq in new[]
            {
                new SessionNewGameRequest { SlotCount = 10 },
                new SessionNewGameRequest { GameSpeed = "Slow" },
                new SessionNewGameRequest { WorldSize = "Huge" },
                new SessionNewGameRequest { EndGameConditions = "EndGameDefinition_HiddenMode" },
                new SessionNewGameRequest { ExtraGameOptions = new() { ["GameOption_MapShape"] = "DebugFlat" } }
            })
            {
                var res = LobbyChoicesValidator.ValidateRequest(badReq, snapshot);
                string summary = res.FormatSummary();
                Assert(!res.IsValid && summary.Contains("Unavailable", StringComparison.Ordinal),
                    $"Expected hidden/non-visible state rejection, got: {summary}");
            }
            Assert(!LobbyChoicesValidator.IsVisibleState(new LobbyOptionValueDto { Value = "x", Visibility = "Hidden" }) &&
                   !LobbyChoicesValidator.IsVisibleState(new LobbyOptionValueDto { Value = "x", Visibility = "None" }) &&
                   !LobbyChoicesValidator.IsVisibleState(new LobbyOptionValueDto { Value = "x", Visibility = null }) &&
                   !LobbyChoicesValidator.IsVisibleState(new LobbyOptionValueDto { Value = "x", Visibility = "  " }) &&
                   !LobbyChoicesValidator.IsVisibleState(new LobbyOptionValueDto { Value = "x", Visibility = "Unknown" }) &&
                   !LobbyChoicesValidator.IsVisibleState(new LobbyOptionValueDto { Value = "x", Visibility = "Unknown:OptionUnavailable" }) &&
                   !LobbyChoicesValidator.IsVisibleState(new LobbyOptionValueDto { Value = "x", Visibility = "Visible, Hidden" }) &&
                   LobbyChoicesValidator.IsVisibleState(new LobbyOptionValueDto { Value = "x", Visibility = "Visible" }) &&
                   LobbyChoicesValidator.IsVisibleState(new LobbyOptionValueDto { Value = "x", Visibility = "Normal" }),
                "IsVisibleState must fail closed on Hidden/None/null/blank/Unknown/compound-hidden and allow explicit visible states.");
        });

        run("R45.4: ExtraGameOptions validates prefix, duplicates, unknown keys, and values", () =>
        {
            var snapshot = BuildSampleSnapshot();
            var ok = LobbyChoicesValidator.ValidateRequest(new SessionNewGameRequest
            {
                ExtraGameOptions = new()
                {
                    ["GameOption_MapShape"] = "Pangaea"
                }
            }, snapshot);
            Assert(ok.IsValid, $"Valid ExtraGameOptions must pass, got: {ok.FormatSummary()}");

            var nullVis = LobbyChoicesValidator.ValidateRequest(new SessionNewGameRequest
            {
                ExtraGameOptions = new()
                {
                    ["GameOption_MenuNullVisibility"] = "Enabled"
                }
            }, snapshot);
            Assert(!nullVis.IsValid && nullVis.FormatSummary().Contains("Unavailable", StringComparison.Ordinal),
                $"Null Visibility must fail closed as Unavailable, got: {nullVis.FormatSummary()}");

            var badVal = LobbyChoicesValidator.ValidateRequest(new SessionNewGameRequest
            {
                ExtraGameOptions = new() { ["GameOption_MapShape"] = "RingWorld" }
            }, snapshot);
            Assert(!badVal.IsValid &&
                   badVal.FormatSummary().Contains("Continents", StringComparison.Ordinal) &&
                   badVal.FormatSummary().Contains("Pangaea", StringComparison.Ordinal) &&
                   !badVal.FormatSummary().Contains("DebugFlat", StringComparison.Ordinal),
                $"Invalid ExtraGameOptions value must list visible values only: {badVal.FormatSummary()}");

            var unknownKey = LobbyChoicesValidator.ValidateRequest(new SessionNewGameRequest
            {
                ExtraGameOptions = new() { ["GameOption_NonExistent"] = "True" }
            }, snapshot);
            Assert(!unknownKey.IsValid && unknownKey.FormatSummary().Contains("GameOption_NonExistent", StringComparison.Ordinal),
                "Unknown ExtraGameOptions key must be rejected.");

            var duplicateCore = LobbyChoicesValidator.ValidateRequest(new SessionNewGameRequest
            {
                ExtraGameOptions = new() { ["GameOption_GameSpeed"] = "Fast" }
            }, snapshot);
            Assert(!duplicateCore.IsValid && duplicateCore.FormatSummary().Contains("Duplicate core option", StringComparison.Ordinal),
                "Core option inside ExtraGameOptions must be rejected.");

            var badPrefix = LobbyChoicesValidator.ValidateRequest(new SessionNewGameRequest
            {
                ExtraGameOptions = new() { ["MapShape"] = "Pangaea" }
            }, snapshot);
            Assert(!badPrefix.IsValid && badPrefix.FormatSummary().Contains("GameOption_", StringComparison.Ordinal),
                "ExtraGameOptions key without GameOption_ prefix must be rejected.");

            var ws = LobbyChoicesValidator.ValidateRequest(new SessionNewGameRequest { WorldSize = "   " }, snapshot);
            Assert(!ws.IsValid, "Whitespace-only override must be rejected.");
        });

        run("R45.5: LobbyChoicesSnapshotDto preserves wire JSON names and BridgeApiClient reads 200/409", () =>
        {
            const string legacyJson = """
                {
                  "PluginVersion": "0.6.20",
                  "Modules": { "Bridge": "b1", "Contracts": "c1", "Simulation": "s1" },
                  "Options": [
                    {
                      "Name": "GameOption_WorldSize",
                      "Current": "Small",
                      "Values": [
                        { "Value": "Small", "Visibility": "Visible" },
                        { "Value": "Normal", "Visibility": "Visible" }
                      ]
                    }
                  ]
                }
                """;
            var parsed = JsonSerializer.Deserialize<LobbyChoicesSnapshotDto>(legacyJson);
            Assert(parsed != null && parsed.PluginVersion == "0.6.20" && parsed.Modules?.Contracts == "c1" &&
                   parsed.Options.Count == 1 && parsed.Options[0].Name == "GameOption_WorldSize" &&
                   parsed.Options[0].Current == "Small" && parsed.Options[0].Values.Count == 2 &&
                   !parsed.Options[0].IsCoreOption,
                "Legacy lobby-choices JSON must deserialize cleanly into LobbyChoicesSnapshotDto.");

            string serialized = JsonSerializer.Serialize(BuildSampleSnapshot());
            Assert(serialized.Contains("\"PluginVersion\"", StringComparison.Ordinal) &&
                   serialized.Contains("\"Options\"", StringComparison.Ordinal) &&
                   serialized.Contains("\"IsCoreOption\"", StringComparison.Ordinal) &&
                   serialized.Contains("\"Visibility\"", StringComparison.Ordinal),
                "Serialized LobbyChoicesSnapshotDto must retain PascalCase wire property names.");

            using (var okHttp = new HttpClient(new StubHandler(req =>
            {
                Assert(req.Method == HttpMethod.Get && req.RequestUri?.PathAndQuery == "/api/v1/session/lobby-choices",
                    $"Unexpected request: {req.Method} {req.RequestUri}");
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(legacyJson, Encoding.UTF8, "application/json")
                };
            })) { BaseAddress = new Uri("http://127.0.0.1:18765") })
            using (var client = new BridgeApiClient(okHttp))
            {
                var dto = client.GetLobbyChoicesAsync(CancellationToken.None).GetAwaiter().GetResult();
                Assert(dto != null && dto.Options.Count == 1 && dto.Options[0].Current == "Small",
                    "BridgeApiClient.GetLobbyChoicesAsync must return deserialized snapshot on 200 OK.");
            }

            using (var conflictHttp = new HttpClient(new StubHandler(_ =>
                new HttpResponseMessage(HttpStatusCode.Conflict))) { BaseAddress = new Uri("http://127.0.0.1:18765") })
            using (var client = new BridgeApiClient(conflictHttp))
            {
                var dto = client.GetLobbyChoicesAsync(CancellationToken.None).GetAwaiter().GetResult();
                Assert(dto == null, "BridgeApiClient.GetLobbyChoicesAsync must return null on 409 Conflict.");
            }
        });

        run("R45.6: Verify-LiveArena.ps1, Bridge choices, runners, and city_admin op SSOT wiring", () =>
        {
            string root = FindRepoRoot();
            string ps1 = File.ReadAllText(Path.Combine(root, "scripts", "Verify-LiveArena.ps1"));
            Assert(ps1.Contains("function Get-DuplicateRootPluginDlls", StringComparison.Ordinal) &&
                   ps1.Contains("HumankindLLMBridge*.dll", StringComparison.Ordinal) &&
                   ps1.Contains("HumankindArena.Contracts*.dll", StringComparison.Ordinal) &&
                   ps1.Contains("DuplicateRootPlugins=$($duplicateRootDlls.Count)", StringComparison.Ordinal) &&
                   ps1.Contains("DuplicateRootPluginPath=", StringComparison.Ordinal) &&
                   ps1.Contains(@"backups\duplicate-root-plugin\$stamp", StringComparison.Ordinal) &&
                   ps1.Contains("quarantine_manifest.json", StringComparison.Ordinal) &&
                   ps1.Contains("Move-Item -LiteralPath $srcPath -Destination $destPath -Force", StringComparison.Ordinal) &&
                   ps1.Contains("Test-GameActive", StringComparison.Ordinal) &&
                   ps1.Contains("remainingDuplicates", StringComparison.Ordinal) &&
                   ps1.Contains("if ($remainingDuplicates.Count -gt 0)", StringComparison.Ordinal) &&
                   ps1.Contains("IntegrityOk=$integrityOk", StringComparison.Ordinal),
                "Verify-LiveArena.ps1 must detect, report, quarantine with SHA-256 manifest, and re-verify zero duplicate root plugin DLLs.");

            string choicesCs = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "SessionController.Choices.cs"));
            Assert(choicesCs.Contains("out LobbyChoicesSnapshotDto choices", StringComparison.Ordinal) &&
                   choicesCs.Contains("IsCoreOption = isCoreOption", StringComparison.Ordinal) &&
                   choicesCs.Contains("Databases.GetDatabase<GameOptionDefinition>(false)", StringComparison.Ordinal) &&
                   choicesCs.Contains("definitions.GetValues()", StringComparison.Ordinal) &&
                   choicesCs.Contains("TextGameOptionDefinition", StringComparison.Ordinal) &&
                   choicesCs.Contains("IsExcludedExtraLobbyOption", StringComparison.Ordinal),
                "SessionController.Choices.cs must emit typed LobbyChoicesSnapshotDto with core + selectable extra options.");

            string scenarioRunner = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Scenarios", "ScenarioRunner.cs"));
            string matchRunner = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "ArenaMatchRunner.cs"));
            Assert(scenarioRunner.Contains("LobbyChoicesValidator.RequireValidAsync(bridge,request,ct);", StringComparison.Ordinal) &&
                   matchRunner.Contains("LobbyChoicesValidator.RequireValidAsync(_bridge, _config.NewGameOptions, ct);", StringComparison.Ordinal),
                "Both ScenarioRunner and ArenaMatchRunner must validate lobby choices before StartNewGameAsync.");

            Assert(TurnToolCatalog.TryGetSpec("city_admin", out var spec) && spec != null,
                "city_admin spec must exist in TurnToolCatalog.");
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(spec!.OpenAiDefinition));
            var opEnum = doc.RootElement.GetProperty("function").GetProperty("parameters")
                .GetProperty("properties").GetProperty("op").GetProperty("enum")
                .EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert(opEnum.SequenceEqual(SimulationOrderToolHandler.CityAdminOps),
                "city_admin.op schema enum must match SimulationOrderToolHandler.CityAdminOps.");
        });
    }
}
