using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Llm;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static class MR02PurityBudgetAndDiffTests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        static EmpireCompleteHumanView MakeLegacyView(int turn = 60, int seat = 1) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "mr02-audit",
                LoadId = "load-1",
                BridgeVersion = "0.6.14",
                EmpireIndex = seat,
                Turn = turn,
                SandboxFrame = 100,
                WorldWidth = 20,
                WorldHeight = 10,
                NumberOfMajorEmpires = 4,
                KnownFameStandings = new()
                {
                    new() { EmpireIndex = seat, IsSelf = true },
                    new() { EmpireIndex = 2 },
                    new() { EmpireIndex = 3 }
                }
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 500f,
                MoneyStockExact = 500m,
                MoneyNet = 20f,
                MoneyNetExact = 20m,
                InfluenceStock = 300f,
                InfluenceStockExact = 300m,
                Stability = 80f
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 2,
                CurrentFactionName = "Faction_Test",
                AffinityStatus = new Dictionary<string, string> { ["CooldownTurns"] = "0" }
            },
            Map = new MapVisionState
            {
                ExploredTerritories = new()
                {
                    new()
                    {
                        TerritoryIndex = 7,
                        OwnerEmpireIndex = seat,
                        DominantCultureEmpireIndex = 2
                    }
                }
            },
            Settlements = new()
            {
                new()
                {
                    SettlementGuid = 501,
                    Name = "TestCity",
                    Status = "City",
                    Population = 6f
                }
            },
            Diplomacy = new DiplomacyCompleteState
            {
                NumberOfAlliances = 0,
                NumberOfWars = 0,
                LiegeEmpireIndex = -1,
                MajorRelations = new()
                {
                    new()
                    {
                        OtherEmpireIndex = 2,
                        OtherIsAlive = true,
                        DiplomaticState = "Peace",
                        ActiveAgreements = "",
                        IsAtWar = false,
                        AvailableActions = new()
                        {
                            new() { Action = "ProposeTrade", IsAvailable = true }
                        }
                    },
                    new()
                    {
                        OtherEmpireIndex = 3,
                        OtherIsAlive = true,
                        DiplomaticState = "Peace",
                        ActiveAgreements = "",
                        IsAtWar = false
                    }
                }
            },
            Military = new MilitaryCompleteState()
        };

        var validTicket = new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" };

        run("MR02-P0-3a: aesthete_culture_bomb and unknown affinity never fake Applied under unrelated treasury drift", () =>
        {
            var before = MakeLegacyView();
            var driftOnly = MakeLegacyView();
            driftOnly.Meta.SandboxFrame = 101;
            driftOnly.Economy.MoneyStock = 420f;
            driftOnly.Economy.MoneyStockExact = 420m;
            driftOnly.Economy.InfluenceStock = 350f;
            driftOnly.Economy.InfluenceStockExact = 350m;

            var bombCmd = new GameActionCommandDto
            {
                ActionType = "use_affinity_ability",
                Parameters = new() { ["ability"] = "aesthete_culture_bomb", ["territoryIndex"] = "7" }
            };
            var driftOutcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, bombCmd, validTicket, before, driftOnly);
            Assert(driftOutcome.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"aesthete_culture_bomb without cooldown+territory diff must be PendingOrUnverified; got {driftOutcome.Outcome}: {driftOutcome.Feedback}");

            var converted = MakeLegacyView();
            converted.Meta.SandboxFrame = 101;
            converted.EraAndCulture.AffinityStatus["CooldownTurns"] = "5";
            converted.Map.ExploredTerritories[0].DominantCultureEmpireIndex = 1;
            var okOutcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, bombCmd, validTicket, before, converted);
            Assert(okOutcome.Outcome == OrderOutcomeKind.Applied,
                $"aesthete_culture_bomb with cooldown activation + target conversion must verify Applied; got {okOutcome.Outcome}: {okOutcome.Feedback}");

            var unknownCmd = new GameActionCommandDto
            {
                ActionType = "use_affinity_ability",
                Parameters = new() { ["ability"] = "future_unwired_affinity" }
            };
            var unknownOutcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, unknownCmd, validTicket, before, converted);
            Assert(unknownOutcome.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Unknown affinity ability must fail closed as PendingOrUnverified; got {unknownOutcome.Outcome}: {unknownOutcome.Feedback}");
        });

        run("MR02-P0-3b: militarist_raise_militia never returns Applied when no army spawned, even under concurrent population drop", () =>
        {
            var before = MakeLegacyView();
            var starvationDrop = MakeLegacyView();
            starvationDrop.Meta.SandboxFrame = 101;
            starvationDrop.Settlements[0].Population = 4f;

            var cmd = new GameActionCommandDto
            {
                ActionType = "use_affinity_ability",
                Parameters = new() { ["ability"] = "militarist_raise_militia", ["settlementGuid"] = "501" }
            };
            var dropOutcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, validTicket, before, starvationDrop);
            Assert(dropOutcome.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Population drop without spawned army must be PendingOrUnverified; got {dropOutcome.Outcome}: {dropOutcome.Feedback}");

            var noChange = MakeLegacyView();
            noChange.Meta.SandboxFrame = 101;
            var noSpawnOutcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, validTicket, before, noChange);
            Assert(noSpawnOutcome.Outcome == OrderOutcomeKind.Failed,
                $"No spawn and no pop drop must report Failed; got {noSpawnOutcome.Outcome}: {noSpawnOutcome.Feedback}");

            var spawned = MakeLegacyView();
            spawned.Meta.SandboxFrame = 101;
            spawned.Settlements[0].Population = 4f;
            spawned.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 9001,
                OwnerEmpireIndex = 1,
                Column = 3,
                Row = 2,
                Units = new() { new UnitCompleteState { UnitGuid = 9002 } }
            });
            var okOutcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, validTicket, before, spawned);
            Assert(okOutcome.Outcome == OrderOutcomeKind.Applied,
                $"Spawned own army must verify Applied; got {okOutcome.Outcome}: {okOutcome.Feedback}");
        });

        run("MR02-P0-3c: Legacy configure_gift without entityGuid rejects unrelated money/influence drift and third-party gifts", () =>
        {
            var before = MakeLegacyView();
            var cmd = new GameActionCommandDto
            {
                ActionType = "configure_gift",
                Parameters = new() { ["op"] = "propose", ["otherEmpireIndex"] = "2", ["money"] = "50" }
            };

            var unrelated = MakeLegacyView();
            unrelated.Meta.SandboxFrame = 101;
            unrelated.Economy.MoneyStock = 450f;
            unrelated.Economy.MoneyStockExact = 450m;
            unrelated.Economy.InfluenceStock = 260f;
            unrelated.Economy.InfluenceStockExact = 260m;
            unrelated.Diplomacy.PendingGifts.Add(new GiftPropositionDto
            {
                GiftPropositionIndex = 4,
                IsInitiator = true,
                InitiatorEmpireIndex = 1,
                OtherEmpireIndex = 3, // different empire!
                Status = "Proposed",
                MoneyExact = 50m,
                MoneyCurrent = 50f
            });
            var badOutcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, validTicket, before, unrelated);
            Assert(badOutcome.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Unrelated treasury drift + E3 gift must not verify E2 gift; got {badOutcome.Outcome}: {badOutcome.Feedback}");

            var matched = MakeLegacyView();
            matched.Meta.SandboxFrame = 101;
            matched.Diplomacy.PendingGifts.Add(new GiftPropositionDto
            {
                GiftPropositionIndex = 5,
                IsInitiator = true,
                InitiatorEmpireIndex = 1,
                OtherEmpireIndex = 2,
                Status = "Proposed",
                MoneyExact = 50m,
                MoneyCurrent = 50f
            });
            var okOutcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, validTicket, before, matched);
            Assert(okOutcome.Outcome == OrderOutcomeKind.Applied,
                $"Bound E2 gift proposal matching requested money must verify Applied; got {okOutcome.Outcome}: {okOutcome.Feedback}");
        });

        run("MR02-P0-3d: diplomatic_action rejects AvailableActions churn, third-party war/alliance counts, and treasury drift", () =>
        {
            var before = MakeLegacyView();
            var cmd = new GameActionCommandDto
            {
                ActionType = "diplomatic_action",
                Parameters = new() { ["otherEmpireIndex"] = "2", ["action"] = "ProposeAlliance" }
            };

            var churn = MakeLegacyView();
            churn.Meta.SandboxFrame = 101;
            churn.Diplomacy.MajorRelations[0].AvailableActions.Clear();
            churn.Diplomacy.NumberOfAlliances = 1;
            churn.Diplomacy.NumberOfWars = 1;
            churn.Economy.InfluenceStock = 200f;
            churn.Economy.InfluenceStockExact = 200m;
            churn.Economy.MoneyStock = 300f;
            churn.Economy.MoneyStockExact = 300m;
            var churnOutcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, validTicket, before, churn);
            Assert(churnOutcome.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"AvailableActions churn + unrelated treasury/global counters must be PendingOrUnverified; got {churnOutcome.Outcome}: {churnOutcome.Feedback}");

            var boundChange = MakeLegacyView();
            boundChange.Meta.SandboxFrame = 101;
            boundChange.Diplomacy.MajorRelations[0].DiplomaticState = "Alliance";
            var okOutcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, validTicket, before, boundChange);
            Assert(okOutcome.Outcome == OrderOutcomeKind.Applied,
                $"Bound E2 DiplomaticState transition must verify Applied; got {okOutcome.Outcome}: {okOutcome.Feedback}");
        });

        run("MR02-P0-3e: clear_bought_trade uses exact decimal delta without -0.1f literal and SocietyAndDiplomacyDiffVerifier splits are <= 600 lines", () =>
        {
            string root = FindRepoRoot();
            string diffsDir = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs");
            foreach (string file in new[]
            {
                "SocietyAndDiplomacyDiffVerifier.cs",
                "SocietyAndDiplomacyDiffVerifier.Affinity.cs",
                "SocietyAndDiplomacyDiffVerifier.Diplomacy.cs"
            })
            {
                string full = Path.Combine(diffsDir, file);
                Assert(File.Exists(full), $"Missing split file: {file}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines <= 600, $"{file} has {lines} lines, expected <= 600.");
                string text = File.ReadAllText(full);
                Assert(!text.Contains("- 0.1f", StringComparison.Ordinal), $"{file} must not contain magic '- 0.1f' literal.");
            }
        });

        run("MR02-P0-4a: Context budget invariant (input + output + reserve <= window) holds across sizes and dense 2.5 chars/token", () =>
        {
            foreach (int window in new[] { 200_000, 400_000, 500_000, 1_000_000, 5_000_000 })
            {
                var cfg = new PromptContextBudgetConfig
                {
                    ContextWindowTokens = window,
                    TargetContextUtilizationRatio = 0.70,
                    OutputReserveTokens = 393_216,
                    SystemAndToolSchemaReserveTokens = 36_000,
                    EnableHighCapacityPromptBudget = true
                };
                long reserve = (long)cfg.OutputReserveTokens + cfg.SystemAndToolSchemaReserveTokens;
                if (reserve <= window)
                {
                    Assert(cfg.EffectiveInputTokenBudget + reserve <= window,
                        $"Window {window} overflowed: input={cfg.EffectiveInputTokenBudget}, reserve={reserve}.");
                }
                else
                {
                    Assert(cfg.EffectiveInputTokenBudget == 0,
                        $"Window {window} smaller than reserve {reserve} must clamp input budget to 0.");
                }
                Assert(cfg.EffectiveInputTokenBudget <= 570_000,
                    $"EffectiveInputTokenBudget must stay <= 570,000; got {cfg.EffectiveInputTokenBudget}.");
                Assert(cfg.EffectiveInputCharBudget <= 1_250_000,
                    $"EffectiveInputCharBudget must stay <= 1,250,000; got {cfg.EffectiveInputCharBudget}.");
            }

            var hi = PromptBudgetPolicy.HighCapacity1M70;
            double worstCaseDenseTokens = (hi.TargetUserPromptChars + hi.ContinuationHardBudgetChars) / 2.5;
            Assert(worstCaseDenseTokens + 393_216 + 36_000 <= 1_000_000,
                $"Simultaneous max user prompt + continuation at 2.5 chars/tok overflowed 1M: {worstCaseDenseTokens:F0} + 429,216.");
            Assert(hi.TargetUserPromptChars <= 420_000 && hi.ContinuationHardBudgetChars <= 1_250_000,
                "HighCapacity1M70 char caps exceeded.");

            // Legacy 80K/64K constants must stay completely untouched.
            Assert(ToolOutputContinuationCompactor.TriggerChars == 64_000 &&
                   ToolOutputContinuationCompactor.ReadOnlyTargetChars == 60_000 &&
                   ToolOutputContinuationCompactor.HardBudgetChars == 80_000 &&
                   PromptBudgetPolicy.Legacy80K.ContinuationTriggerChars == 64_000 &&
                   PromptBudgetPolicy.Legacy80K.ContinuationHardBudgetChars == 80_000,
                "Legacy 80K/64K continuation constants must remain untouched.");
        });

        run("MR02-P0-4b: DeepSeek 1017, 1214, and dual 1017+1214 profiles have MaxRetries=5, 1M reserves, and zero API keys", () =>
        {
            string root = FindRepoRoot();
            foreach (var (rel, expectedDefaultModel, isDual) in new[]
            {
                ("scripts/profiles/xs-deepseek-1214.example.json", "deepseek-v4.1-flash-1214", false),
                ("scripts/profiles/xs-deepseek-1017.example.json", "deepseek-v4.1-flash-1017", false),
                ("scripts/profiles/xs-dual-deepseek-1017-1214.example.json", "deepseek-v4.1-flash-1214", true)
            })
            {
                string raw = File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!raw.Contains("ApiKey", StringComparison.OrdinalIgnoreCase) &&
                       !raw.Contains("sk-", StringComparison.OrdinalIgnoreCase),
                    $"Profile {rel} must not contain secrets.");
                var cfg = JsonSerializer.Deserialize<ArenaMatchConfig>(raw, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
                Assert(cfg.DefaultModelProfile.Model == expectedDefaultModel &&
                       cfg.DefaultModelProfile.MaxRetries == 5 &&
                       !cfg.DefaultModelProfile.Stream &&
                       cfg.DefaultModelProfile.MaxOutputTokens == 393_216 &&
                       cfg.DefaultModelProfile.ReasoningEffort == "max",
                    $"Profile {rel} default model settings mismatch.");
                Assert(cfg.ContextBudget.EffectiveInputTokenBudget <= 570_000 &&
                       cfg.ContextBudget.EffectiveInputTokenBudget + cfg.ContextBudget.OutputReserveTokens + cfg.ContextBudget.SystemAndToolSchemaReserveTokens <= cfg.ContextBudget.ContextWindowTokens,
                    $"Profile {rel} context budget overflows window.");
                if (isDual)
                {
                    Assert(cfg.ResolveProfileForEmpire(0).Model == "deepseek-v4.1-flash-1214" &&
                           cfg.ResolveProfileForEmpire(2).Model == "deepseek-v4.1-flash-1214" &&
                           cfg.ResolveProfileForEmpire(1).Model == "deepseek-v4.1-flash-1017" &&
                           cfg.ResolveProfileForEmpire(3).Model == "deepseek-v4.1-flash-1017",
                        "Dual DeepSeek profile seat assignments must map 0,2=1214 and 1,3=1017.");
                    for (int seat = 0; seat < 4; seat++)
                        Assert(cfg.ResolveProfileForEmpire(seat).MaxRetries == 5 && !cfg.ResolveProfileForEmpire(seat).Stream,
                            $"Seat {seat} in dual profile must have MaxRetries=5 and Stream=false.");
                }
            }
        });

        run("MR02-P1-3: LobbyChoicesValidator fails closed on null/blank/Unknown/unrecognized visibility and Bridge records explicit errors", () =>
        {
            foreach (string? bad in new string?[] { null, "", "   ", "Unknown", "Unknown:NullReferenceException", "Error:Fail", "Hidden", "Visible, Hidden", "UnrecognizedToken" })
            {
                Assert(!LobbyChoicesValidator.IsVisibleState(new LobbyOptionValueDto { Value = "Normal", Visibility = bad }),
                    $"Visibility='{bad ?? "<null>"}' must fail closed.");
            }
            foreach (string good in new[] { "Visible", "Normal", "Default", "Enabled" })
            {
                Assert(LobbyChoicesValidator.IsVisibleState(new LobbyOptionValueDto { Value = "Normal", Visibility = good }),
                    $"Visibility='{good}' must be accepted.");
            }
            string root = FindRepoRoot();
            string bridgeChoices = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "SessionController.Choices.cs"));
            Assert(!bridgeChoices.Contains("catch (Exception) { }", StringComparison.Ordinal) &&
                   bridgeChoices.Contains("\"Unknown:\"", StringComparison.Ordinal) &&
                   bridgeChoices.Contains("\"God\"", StringComparison.Ordinal) &&
                   bridgeChoices.Contains("\"Sandbox\"", StringComparison.Ordinal) &&
                   bridgeChoices.Contains("\"Instant\"", StringComparison.Ordinal),
                "SessionController.Choices.cs must not swallow exceptions to null Visibility and must exclude God/Sandbox/Instant options.");
        });

        run("MR02-P1-6 & P2-2: LiveArenaStateTracker removes ?? 0 sentinel, WatchLateGame projects anonymously, and test_release_integrity has no hardcoded X:\\legacy path", () =>
        {
            string root = FindRepoRoot();
            string tracker = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.OverlayHud", "LiveArenaStateTracker.cs"));
            string snapModels = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.OverlayHud", "OverlaySnapshotModels.cs"));
            string layout = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.OverlayHud", "TopLeftOverlayForm.Layout.cs"));
            Assert(!tracker.Contains("overview?.Spectator?.VisionEmpireIndex ?? 0", StringComparison.Ordinal) &&
                   snapModels.Contains("public int? VisionEmpireIndex { get; init; }", StringComparison.Ordinal) &&
                   layout.Contains("FormatVisionMode(string raw, int? empIdx)", StringComparison.Ordinal),
                "Spectator VisionEmpireIndex must be nullable with no ?? 0 default.");

            string releaseTest = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "ReleaseIntegrityPortTests.cs"));
            Assert(!releaseTest.Contains(@"X:\legacy\project", StringComparison.OrdinalIgnoreCase),
                "ReleaseIntegrityPortTests.cs must not hardcode developer path X:\\legacy\\project.");

            string watchLate = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.WebDashboard", "Watch", "WatchLateGame.cs"));
            Assert(watchLate.Contains("WatchNuclearStrike", StringComparison.Ordinal) &&
                   watchLate.Contains("WatchCongressSummary", StringComparison.Ordinal) &&
                   watchLate.Contains("WatchStealthSummary", StringComparison.Ordinal) &&
                   watchLate.Contains("WatchAirMissileSummary", StringComparison.Ordinal) &&
                   watchLate.Contains("AnonymousStealthSightings", StringComparison.Ordinal) &&
                   !watchLate.Contains("KnownBallots", StringComparison.Ordinal) &&
                   !watchLate.Contains("DetectionPerMajorEmpireIndex", StringComparison.Ordinal),
                "WatchLateGame.cs must cover Nuclear/Congress/Stealth/Air without leaking ballots or detection arrays.");
        });
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln above AppContext.BaseDirectory.");
    }
}
