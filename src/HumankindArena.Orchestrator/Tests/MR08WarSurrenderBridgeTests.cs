using System.Reflection;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-08 Alpha verification suite (War &amp; Surrender):
/// 1) BetterPropositionPossible (4096) nullable DTO fields + SurrenderBinding.Review() v1/v2 stability
/// 2) SurrenderWarScoreMath.TryComputeBalance boundaries matching IL CheckWarScoreForSurrender (RVA=0xCB258)
/// 3) SurrenderSelection diagnostic message + LiveSurrender/WarDiplomacyDetails wiring
/// 4) BattleAckShimConstants parity (3000/20000/StateSiegeContinued=20) + ZeroRenderBattleAckShim _order153Count reset
/// 5) OverlayHud LatestReasoningTokens nullable purge + Bridge non-catch MUST_PURGE purges &amp; C# 7.3 hygiene
/// </summary>
public static class MR08WarSurrenderBridgeTests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    File.Exists(Path.Combine(dir.FullName, "docs", "FallbackAuditAllowlist.json")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repo root.");
        }

        static string StripComments(string source) =>
            Regex.Replace(source, @"//[^\r\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);

        static string StripCommentsAndStrings(string source) =>
            Regex.Replace(
                source,
                @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
                string.Empty,
                RegexOptions.Singleline);

        static EmpireCompleteHumanView BuildForcedDraftView(decimal? warScore, decimal? demandCost, decimal? terrCost, string failureFlags)
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "game-mr08",
                    LoadId = "load-mr08",
                    Turn = 356,
                    SandboxFrame = 10,
                    EmpireIndex = 1,
                    NumberOfMajorEmpires = 3,
                    IsAlive = true,
                    IsReady = false,
                    BridgeVersion = ArenaRelease.Current,
                    KnownFameStandings = new List<FameStandingDto>
                    {
                        new FameStandingDto { EmpireIndex = 1 },
                        new FameStandingDto { EmpireIndex = 2 }
                    }
                },
                Diplomacy = new DiplomacyCompleteState
                {
                    MajorRelations = new List<MajorDiplomaticRelationDto>
                    {
                        new MajorDiplomaticRelationDto
                        {
                            OtherEmpireIndex = 2,
                            OtherEmpireName = "Empire 2",
                            OtherIsAlive = true,
                            IsAtWar = true,
                            DiplomaticState = "War",
                            WarScoreStatus = "Direct",
                            Conflict = new EmbassyConflictDto
                            {
                                ViewerEmpireIndex = 1,
                                PartnerEmpireIndex = 2,
                                RelationState = "War",
                                EffectiveState = "War",
                                SurrenderSlotsRead = true
                            },
                            AvailableActions = new List<DiplomaticActionOptionDto>
                            {
                                new DiplomaticActionOptionDto
                                {
                                    Action = "DeclareSurrender",
                                    IsAvailable = false,
                                    CanAfford = false,
                                    FailureFlags = failureFlags
                                }
                            }
                        }
                    },
                    SurrenderPropositions = new List<SurrenderPropositionDto>
                    {
                        new SurrenderPropositionDto
                        {
                            OfferReference = new string('A', 64),
                            WinnerEmpireIndex = 1,
                            LoserEmpireIndex = 2,
                            EmpireToFill = 1,
                            EditorSlot = "ForcedOtherToSurrenderProposition",
                            ReceivesEdits = true,
                            IncludedTermsComplete = true,
                            Status = "None",
                            WinnerWarScoreExact = warScore,
                            IncludedDemandCostExact = demandCost,
                            IncludedTerritoriesCostExact = terrCost,
                            MoneyRetributionIncluded = false,
                            SubmissionIncluded = false,
                            IncludedTerritoryIndices = new List<int>(),
                            TerritoryTerms = new List<SurrenderTerritoryTermDto>(),
                            DemandTerms = new List<SurrenderDemandTermDto>()
                        }
                    }
                }
            };
            return view;
        }

        run("MR08-01: SurrenderPropositionDto balance fields are nullable and preserve SurrenderBinding.Review v1/v2 hashes", () =>
        {
            var fresh = new SurrenderPropositionDto();
            Assert(fresh.TotalIncludedWarCostExact == null &&
                   fresh.RemainingWarScoreExact == null &&
                   fresh.BetterPropositionPossible == null,
                "New SurrenderPropositionDto balance fields must default to null.");

            // v1 draft (IsObsolete set to bool)
            var v1 = new SurrenderPropositionDto
            {
                OfferReference = new string('B', 64),
                WinnerEmpireIndex = 1,
                LoserEmpireIndex = 2,
                EmpireToFill = 1,
                EditorSlot = "ForcedOtherToSurrenderProposition",
                ReceivesEdits = true,
                IncludedTermsComplete = true,
                Status = "None",
                WinnerWarScoreExact = 50m,
                IncludedDemandCostExact = 20m,
                IncludedTerritoriesCostExact = 24m,
                DemandTerms = new List<SurrenderDemandTermDto>
                {
                    new SurrenderDemandTermDto { DemandIndex = 1, IsObsolete = false, Included = true, NumberOfGrievances = 1 }
                }
            };
            string v1Before = SurrenderBinding.Review(v1);
            v1.TotalIncludedWarCostExact = 44m;
            v1.RemainingWarScoreExact = 6m;
            v1.BetterPropositionPossible = true;
            Assert(SurrenderBinding.Review(v1) == v1Before,
                "Derived BetterPropositionPossible balance fields must not mutate v1 SurrenderBinding.Review() hash.");

            // v2 draft (IsObsolete == null -> surrender/current-claims/v2)
            v1.DemandTerms[0].IsObsolete = null;
            v1.TotalIncludedWarCostExact = null;
            v1.RemainingWarScoreExact = null;
            v1.BetterPropositionPossible = null;
            string v2Before = SurrenderBinding.Review(v1);
            v1.TotalIncludedWarCostExact = 44m;
            v1.RemainingWarScoreExact = 6m;
            v1.BetterPropositionPossible = true;
            Assert(v2Before != v1Before && SurrenderBinding.Review(v1) == v2Before,
                "Derived BetterPropositionPossible balance fields must not mutate v2 SurrenderBinding.Review() hash.");
        });

        run("MR08-02: SurrenderWarScoreMath.TryComputeClientEstimateTotals sums exact components without threshold verdicts and fails closed on nulls", () =>
        {
            static SurrenderPropositionDto Draft(
                decimal? score,
                decimal? demCost,
                decimal? terrCost,
                bool repOn = false,
                int? repCount = null,
                decimal? repPer = null,
                bool subOn = false,
                decimal? subCost = null) => new SurrenderPropositionDto
            {
                WinnerWarScoreExact = score,
                IncludedDemandCostExact = demCost,
                IncludedTerritoriesCostExact = terrCost,
                MoneyRetributionIncluded = repOn,
                MoneyRetributionCount = repCount,
                MoneyRetributionWarCostPerExact = repPer,
                SubmissionIncluded = subOn,
                SubmissionWarCostExact = subCost
            };

            // Pure arithmetic sums (no 5m threshold or flag classification)
            Assert(SurrenderWarScoreMath.TryComputeClientEstimateTotals(Draft(50m, 30m, 15m), out decimal t1, out decimal r1) &&
                   t1 == 45m && r1 == 5m,
                "50 - 45 must yield total 45, unused 5.");

            Assert(SurrenderWarScoreMath.TryComputeClientEstimateTotals(Draft(50m, 30m, 14.9m), out decimal t2, out decimal r2) &&
                   t2 == 44.9m && r2 == 5.1m,
                "50 - 44.9 must yield total 44.9, unused 5.1.");

            Assert(SurrenderWarScoreMath.TryComputeClientEstimateTotals(Draft(50m, 30m, 14m), out decimal t3, out decimal r3) &&
                   t3 == 44m && r3 == 6m,
                "50 - 44 must yield total 44, unused 6.");

            Assert(SurrenderWarScoreMath.TryComputeClientEstimateTotals(Draft(50m, 30m, 20.1m), out decimal t4, out decimal r4) &&
                   t4 == 50.1m && r4 == -0.1m,
                "50 - 50.1 must yield total 50.1, unused -0.1.");

            // Full 4-component exact sum: 10 + 15 + (3 * 2.5) + 12.5 = 45 -> unused 5
            Assert(SurrenderWarScoreMath.TryComputeClientEstimateTotals(Draft(50m, 10m, 15m, true, 3, 2.5m, true, 12.5m), out decimal t5, out decimal r5) &&
                   t5 == 45m && r5 == 5m,
                "4-component sum with reparations and submission must equal 45 with unused 5.");

            // Excluded optional sections must ignore null cost/count terms
            Assert(SurrenderWarScoreMath.TryComputeClientEstimateTotals(Draft(50m, 20m, 25m, false, null, null, false, null), out decimal t6, out decimal r6) &&
                   t6 == 45m && r6 == 5m,
                "Excluded reparations/submission must ignore null optional terms.");

            // Null / invalid required terms fail closed
            Assert(!SurrenderWarScoreMath.TryComputeClientEstimateTotals(null!, out _, out _), "Null DTO must return false.");
            Assert(!SurrenderWarScoreMath.TryComputeClientEstimateTotals(Draft(null, 20m, 25m), out _, out _), "Null score must return false.");
            Assert(!SurrenderWarScoreMath.TryComputeClientEstimateTotals(Draft(50m, null, 25m), out _, out _), "Null demand cost must return false.");
            Assert(!SurrenderWarScoreMath.TryComputeClientEstimateTotals(Draft(50m, 20m, null), out _, out _), "Null territory cost must return false.");
            Assert(!SurrenderWarScoreMath.TryComputeClientEstimateTotals(Draft(50m, 20m, 20m, true, null, 2m), out _, out _), "Included reparations with null count must return false.");
            Assert(!SurrenderWarScoreMath.TryComputeClientEstimateTotals(Draft(50m, 20m, 20m, true, -1, 2m), out _, out _), "Included reparations with negative count must return false.");
            Assert(!SurrenderWarScoreMath.TryComputeClientEstimateTotals(Draft(50m, 20m, 20m, true, 2, null), out _, out _), "Included reparations with null per-cost must return false.");
            Assert(!SurrenderWarScoreMath.TryComputeClientEstimateTotals(Draft(50m, 20m, 20m, false, null, null, true, null), out _, out _), "Included submission with null cost must return false.");
        });

        run("MR08-03: SurrenderSelection explains native BetterPropositionPossible with [ClientEstimate] and LiveSurrender stays pure native", () =>
        {
            var view = BuildForcedDraftView(50m, 30m, 14m, "BetterPropositionPossible");
            string? msg = new SurrenderSelection { Other = 2, Op = "force", Submit = true }.Check(view);
            Assert(msg != null &&
                   msg.Contains("BetterPropositionPossible", StringComparison.Ordinal) &&
                   msg.Contains("[ClientEstimate:", StringComparison.Ordinal) &&
                   msg.Contains("50", StringComparison.Ordinal) &&
                   msg.Contains("44", StringComparison.Ordinal) &&
                   msg.Contains("6", StringComparison.Ordinal) &&
                   !msg.Contains("> 5", StringComparison.Ordinal) &&
                   !msg.Contains("<= 5", StringComparison.Ordinal) &&
                   msg.Contains("submit=false", StringComparison.Ordinal) &&
                   msg.Contains("vassalize=true", StringComparison.Ordinal),
                $"Unexpected BetterPropositionPossible diagnostic: {msg ?? "<null>"}");

            var nullScoreView = BuildForcedDraftView(null, 30m, 14m, "BetterPropositionPossible");
            string? nullMsg = new SurrenderSelection { Other = 2, Op = "force", Submit = true }.Check(nullScoreView);
            Assert(nullMsg != null &&
                   nullMsg.Contains("BetterPropositionPossible", StringComparison.Ordinal) &&
                   nullMsg.Contains("submit=false", StringComparison.Ordinal),
                $"Null-score BetterPropositionPossible diagnostic failed: {nullMsg ?? "<null>"}");

            string root = FindRepoRoot();
            string liveSurrender = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "LiveSurrender.cs"));
            Assert(!liveSurrender.Contains("SurrenderWarScoreMath.TryComputeBalance", StringComparison.Ordinal) &&
                   !liveSurrender.Contains("TryComputeClientEstimateTotals", StringComparison.Ordinal) &&
                   liveSurrender.Contains("spDto.TotalIncludedWarCostExact = null;", StringComparison.Ordinal) &&
                   liveSurrender.Contains("spDto.RemainingWarScoreExact = null;", StringComparison.Ordinal) &&
                   liveSurrender.Contains("spDto.BetterPropositionPossible = null;", StringComparison.Ordinal),
                "LiveSurrender.cs must leave the 3 derived balance/verdict fields null without Bridge recomputation.");

            string warDetails = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "WarDiplomacyDetails.cs"));
            Assert(warDetails.Contains("(demands*10 + captured*25 + whitePeaceBonus) * mult", StringComparison.Ordinal) &&
                   warDetails.Contains("!fromPreviousWhitePeace.HasValue", StringComparison.Ordinal) &&
                   warDetails.Contains("WarScoreGlobalMultiplierExact = globalMultiplier", StringComparison.Ordinal),
                "WarDiplomacyDetails.cs must document the exact IL war-score formula and guard FromPreviousWhitePeace null-safety.");
        });

        run("MR08-04: BattleAckShimConstants parity (3000/20000/StateSiegeContinued=20) and per-load _order153Count reset", () =>
        {
            Assert(BattleAckShimConstants.DefaultRetryBackoffMs == 3000,
                $"Expected DefaultRetryBackoffMs=3000, got {BattleAckShimConstants.DefaultRetryBackoffMs}.");
            Assert(BattleAckShimConstants.DefaultStuckOrderThresholdMs == 20000,
                $"Expected DefaultStuckOrderThresholdMs=20000, got {BattleAckShimConstants.DefaultStuckOrderThresholdMs}.");
            Assert(BattleAckShimConstants.StateSiegeContinued == 20,
                $"Expected StateSiegeContinued=20, got {BattleAckShimConstants.StateSiegeContinued}.");

            var opts = new BattleAckPlanOptions();
            Assert(opts.RetryBackoffMs == 3000 && opts.StuckOrderThresholdMs == 20000,
                "BattleAckPlanOptions defaults must match aligned BattleAckShimConstants.");

            // StateSiegeContinued (20) must never emit Order 137 or any sync order from Planner.
            var siegeContinuedPlan = BattleAckShimPlanner.Plan(
                "g", "l",
                new List<BattleAckBattleSnapshot>
                {
                    new BattleAckBattleSnapshot
                    {
                        BattleGuid = 9001UL,
                        BattleState = BattleAckShimConstants.StateSiegeContinued,
                        CurrentRound = 1,
                        MajorEmpires = new List<BattleAckEmpireSnapshot>
                        {
                            new BattleAckEmpireSnapshot { EmpireIndex = 1, IsControlledByHuman = true, HasAcknowledged = false, IsParticipant = true }
                        }
                    }
                },
                new List<BattleAckSessionMemberSnapshot>(),
                new BattleAckPlanOptions { IsZeroRenderOrHeadless = true, AutoAckBattleResult = true, AutoAckBattleResultDelayMs = 0 },
                1000L,
                new Dictionary<BattleAckDedupKey, long>(),
                new Dictionary<BattleAckOrderKey, long>(),
                new Dictionary<BattleAckBattleStateKey, long>());
            Assert(siegeContinuedPlan.Orders.Count == 0,
                "StateSiegeContinued (20) must emit zero ack orders.");

            string root = FindRepoRoot();
            string shim = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "ZeroRenderBattleAckShim.cs"));
            Assert(shim.Contains("ShimRetryBackoffMs = 3000;", StringComparison.Ordinal) &&
                   shim.Contains("ShimStuckOrderThresholdMs = 20000;", StringComparison.Ordinal) &&
                   shim.Contains("Order153Tracker.ResetPerLoadScope();", StringComparison.Ordinal) &&
                   shim.Contains("Order153Tracker = new BattleAckOrder153Tracker();", StringComparison.Ordinal) &&
                   shim.Contains("_order153Count = 0;", StringComparison.Ordinal),
                "ZeroRenderBattleAckShim.cs must keep 3000/20000 parity and reset Order153Tracker + _order153Count together on load switch.");
        });

        run("MR08-05: OverlayHud and Bridge non-catch MUST_PURGE sites purged cleanly with C# 7.3 and <=1000L hygiene", () =>
        {
            string root = FindRepoRoot();
            string Read(string rel) => File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

            // OverlayHud MP-NUM-ZERO purge
            Assert(Read("src/HumankindArena.OverlayHud/OverlaySnapshotModels.cs").Contains("public int? LatestReasoningTokens { get; init; }", StringComparison.Ordinal),
                "EmpireLiveStatusRow.LatestReasoningTokens must be nullable int?.");
            Assert(!Read("src/HumankindArena.OverlayHud/LiveArenaStateTracker.cs").Contains("call?.ReasoningTokens ?? 0", StringComparison.Ordinal),
                "LiveArenaStateTracker.cs must not coalesce null ReasoningTokens to 0.");
            Assert(Read("src/HumankindArena.OverlayHud/TopLeftOverlayForm.Rendering.cs").Contains("emp.LatestReasoningTokens is int rt ? FormatK(rt) : \"—\"", StringComparison.Ordinal),
                "TopLeftOverlayForm.Rendering.cs must render — for null LatestReasoningTokens.");

            // Bridge 12 MP-COLL-COUNT-ZERO sites purged
            string[] purgedCoalesces =
            {
                "worldSnap?.Tiles?.Length ?? 0",
                "infos?.Data?.Length ?? 0",
                "a.TargetsFailureFlags?.Length ?? 0",
                "rows?.Length ?? 0",
                "(entriesField?.GetValue(working) as Array)?.Length ?? 0",
                "parents?.Length??0",
                "land?.Length??0",
                "poi?.Length??0",
                "queue?.Length??0",
                "_cachedFullViews?.Count ?? 0"
            };
            string[] collFiles =
            {
                "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs",
                "src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs",
                "src/HumankindLLMBridge/Orders/FormationMenus.cs",
                "src/HumankindLLMBridge/Extractors/EraStarProgress.cs",
                "src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs",
                "src/HumankindLLMBridge/Extractors/SciencePrerequisites.cs",
                "src/HumankindLLMBridge/Extractors/StateExtractorCore.cs",
                "src/HumankindLLMBridge/Orders/BoroughPreview.cs",
                "src/HumankindLLMBridge/SnapshotSyncHook.cs"
            };
            foreach (string rel in collFiles)
            {
                string src = StripComments(Read(rel));
                foreach (string bad in purgedCoalesces)
                    Assert(!src.Contains(bad, StringComparison.Ordinal), $"{rel} still contains purged coalesce '{bad}'.");
            }

            // Bridge MP-RET-NEG1 genuine int? conversions + genuine native Tile.ResourceDepositIndex [NativeSentinel]
            Assert(Read("src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs").Contains("private static int? GetTileTerritoryIndex(", StringComparison.Ordinal) &&
                   Read("src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs").Contains("private static int? ResolveCultureEmpireFromBelief(", StringComparison.Ordinal) &&
                   Read("src/HumankindLLMBridge/Extractors/ViewerTradeNetwork.cs").Contains("private static int? MaskRouteEmpireIndex(", StringComparison.Ordinal) &&
                   Read("src/HumankindLLMBridge/NotificationTimelineCache.cs").Contains("internal static int? GetFirstSeenTurn(", StringComparison.Ordinal) &&
                   Read("src/HumankindLLMBridge/Orders/OrderExecutorCore.cs").Contains("private static int? ResolveOptionalTileIndex(", StringComparison.Ordinal) &&
                   Read("src/HumankindLLMBridge/SandboxLegalityAccess.cs").Contains("private static int? TryResolveSimSpawnTile(", StringComparison.Ordinal),
                "All 6 converted Bridge MP-RET-NEG1 methods must return nullable int?.");

            string legality = Read("src/HumankindLLMBridge/SandboxLegalityAccess.cs");
            Assert(legality.Contains("CaptureDiagnostics.Unavailable();\n                return null;", StringComparison.Ordinal) ||
                   legality.Contains("CaptureDiagnostics.Unavailable();\r\n                return null;", StringComparison.Ordinal),
                "TryResolveSimSpawnTile catch block must call CaptureDiagnostics.Unavailable() before returning null.");

            string observedDeposits = Read("src/HumankindLLMBridge/Extractors/ObservedDepositState.cs");
            Assert(observedDeposits.Contains("[NativeSentinel(\"Native Tile.ResourceDepositIndex:", StringComparison.Ordinal),
                "ObservedDepositState.cs must annotate genuine native Tile.ResourceDepositIndex sentinel methods.");

            // Check C# 7.3 & <= 1000L hygiene on Contracts/PlayerScope/Bridge touched files
            string[] strictFiles =
            {
                "src/HumankindArena.Contracts/DiplomaticOfferModels.cs",
                "src/HumankindArena.Contracts/BattleAckShimModels.cs",
                "src/PlayerScope/BridgeGuard/SurrenderWarScoreMath.cs",
                "src/PlayerScope/PlayerRules/SurrenderSelection.cs",
                "src/HumankindLLMBridge/Extractors/LiveSurrender.cs",
                "src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs",
                "src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs",
                "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs",
                "src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs",
                "src/HumankindLLMBridge/Orders/FormationMenus.cs",
                "src/HumankindLLMBridge/Extractors/EraStarProgress.cs",
                "src/HumankindLLMBridge/Extractors/SciencePrerequisites.cs",
                "src/HumankindLLMBridge/Extractors/StateExtractorCore.cs",
                "src/HumankindLLMBridge/Orders/BoroughPreview.cs",
                "src/HumankindLLMBridge/SnapshotSyncHook.cs",
                "src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs",
                "src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs",
                "src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs",
                "src/HumankindLLMBridge/Extractors/ViewerTradeNetwork.cs",
                "src/HumankindLLMBridge/Extractors/ObservedDepositState.cs",
                "src/HumankindLLMBridge/NotificationTimelineCache.cs",
                "src/HumankindLLMBridge/TurnNotificationExtractor.cs",
                "src/HumankindLLMBridge/Orders/OrderExecutorCore.cs",
                "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs",
                "src/HumankindLLMBridge/Orders/SpawnPositionOrders.cs",
                "src/HumankindLLMBridge/Orders/FieldOperations.cs",
                "src/HumankindLLMBridge/Orders/DepositOrders.cs",
                "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs",
                "src/HumankindLLMBridge/SandboxLegalityAccess.cs"
            };
            foreach (string rel in strictFiles)
            {
                string raw = Read(rel);
                int lines = raw.Split('\n').Length;
                Assert(lines <= 1000, $"{rel} exceeds 1000 lines ({lines}).");
                string code = StripCommentsAndStrings(raw);
                Assert(!code.Contains("float.IsFinite", StringComparison.Ordinal),
                    $"{rel} must not use float.IsFinite on net472/netstandard2.0.");
                if (!rel.EndsWith("SurrenderSelection.cs", StringComparison.Ordinal))
                {
                    Assert(!code.Contains("is not ", StringComparison.Ordinal),
                        $"{rel} must not use C# 9 'is not' pattern.");
                }
            }
        });
    }
}
