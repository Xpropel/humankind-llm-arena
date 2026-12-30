using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-05 Society &amp; Diplomacy verification suite (R14 pure native surrender authority):
/// - SR05-SocDiplo-1: Zero 5m threshold / BetterPropositionMaxSlack / verdict synthesis across all 6
///   production surrender files; SurrenderWarScoreMath exposes pure arithmetic totals only and fails
///   closed on IncludedTermsComplete == false.
/// - SR05-SocDiplo-2: LiveSurrender.cs performs zero Bridge balance recomputation and explicitly leaves
///   TotalIncludedWarCostExact, RemainingWarScoreExact, and BetterPropositionPossible null.
/// - SR05-SocDiplo-3: SurrenderOrders.cs, SurrenderSelection.cs, and ActionFailureDiagnostics.FlagEcho.cs
///   rely strictly on native EngineFailureFlags / AvailableActions without 5m rule text or client blocking.
/// - SR05-SocDiplo-4: SurrenderBalance emits pure [ClientEstimate] totals on complete drafts, stays
///   unknown when incomplete (even with stale fields), never synthesizes a native BetterPropositionPossible
///   verdict when FailureFlags is absent/None, and never contradicts native submit/refusal verdicts.
/// - SR05-SocDiplo-5: Line caps, pure LF, zero BOM, balanced delimiters, strict-gate purity, and C# 7.3.
/// </summary>
public static class SR05SocDiploTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR05-SocDiplo-1 (R14): Pure arithmetic SurrenderWarScoreMath has zero 5m threshold and fails closed on incomplete terms", () =>
        {
            SurrenderPropositionDto Make(decimal score, decimal demCost, decimal terrCost, bool? complete) => new()
            {
                IncludedTermsComplete = complete,
                WinnerWarScoreExact = score,
                IncludedDemandCostExact = demCost,
                IncludedTerritoriesCostExact = terrCost
            };

            Assert(!SurrenderWarScoreMath.TryComputeClientEstimateTotals(Make(100m, 40m, 54m, false), out _, out _),
                "IncludedTermsComplete == false must fail closed even when exact component totals are present.");
            Assert(SurrenderWarScoreMath.TryComputeClientEstimateTotals(Make(100m, 40m, 55m, true), out decimal t1, out decimal r1) &&
                   t1 == 95m && r1 == 5m,
                "Complete draft sum must return 95m cost and 5m unused.");
            Assert(SurrenderWarScoreMath.TryComputeClientEstimateTotals(Make(100m, 40m, 54.999m, true), out decimal t2, out decimal r2) &&
                   t2 == 94.999m && r2 == 5.001m,
                "Complete draft sum must return 94.999m cost and 5.001m unused without threshold classification.");
            Assert(SurrenderWarScoreMath.TryComputeClientEstimateTotals(Make(100m, 40m, 60.001m, true), out decimal t3, out decimal r3) &&
                   t3 == 100.001m && r3 == -0.001m,
                "Complete draft sum must return 100.001m cost and -0.001m unused without threshold classification.");
            Assert(SurrenderWarScoreMath.TryComputeClientEstimateTotals(Make(100m, 0m, 95m, null), out decimal t4, out decimal r4) &&
                   t4 == 95m && r4 == 5m,
                "Legacy IncludedTermsComplete == null fixtures must remain supported.");

            string root = FindRepoRoot();
            string[] guarded =
            {
                "src/PlayerScope/BridgeGuard/SurrenderWarScoreMath.cs",
                "src/HumankindLLMBridge/Extractors/LiveSurrender.cs",
                "src/HumankindLLMBridge/Orders/SurrenderOrders.cs",
                "src/PlayerScope/PlayerRules/SurrenderSelection.cs",
                "src/HumankindArena.CliHost/Panels/SurrenderBalance.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/ActionFailureDiagnostics.FlagEcho.cs"
            };
            foreach (string rel in guarded)
            {
                string code = ReadRepo(root, rel);
                Assert(!code.Contains("BetterPropositionMaxSlack", StringComparison.Ordinal) &&
                       !code.Contains("TryComputeBalance", StringComparison.Ordinal) &&
                       !code.Contains("<= 5", StringComparison.Ordinal) &&
                       !code.Contains("> 5 unused", StringComparison.Ordinal) &&
                       !code.Contains("> 5 triggers", StringComparison.Ordinal) &&
                       !code.Contains("5m", StringComparison.Ordinal),
                    $"{rel} still contains hardcoded 5m threshold or legacy TryComputeBalance.");
            }
        });

        run("SR05-SocDiplo-2 (R14): LiveSurrender removes Bridge recomputation and leaves derived verdict fields null", () =>
        {
            string root = FindRepoRoot();
            string src = ReadRepo(root, "src/HumankindLLMBridge/Extractors/LiveSurrender.cs");

            Assert(!src.Contains("SurrenderWarScoreMath", StringComparison.Ordinal) &&
                   !src.Contains("balanceStatus", StringComparison.Ordinal) &&
                   src.Contains("spDto.TotalIncludedWarCostExact = null;", StringComparison.Ordinal) &&
                   src.Contains("spDto.RemainingWarScoreExact = null;", StringComparison.Ordinal) &&
                   src.Contains("spDto.BetterPropositionPossible = null;", StringComparison.Ordinal),
                "LiveSurrender.cs must perform pure native forwarding with all 3 derived verdict fields left null.");

            int returnIdx = src.IndexOf("return spDto;", StringComparison.Ordinal);
            Assert(returnIdx > 0, "LiveSurrender.cs must return spDto.");
            foreach (string cleared in new[]
            {
                "spDto.TotalIncludedWarCostExact = null;",
                "spDto.RemainingWarScoreExact = null;",
                "spDto.BetterPropositionPossible = null;"
            })
            {
                int idx = src.IndexOf(cleared, StringComparison.Ordinal);
                Assert(idx > 0 && idx < returnIdx, $"{cleared} must occur before return spDto;.");
            }
        });

        run("SR05-SocDiplo-3 (R14): SurrenderOrders, SurrenderSelection, and FlagEcho rely on native verdicts only", () =>
        {
            string root = FindRepoRoot();
            string orders = ReadRepo(root, "src/HumankindLLMBridge/Orders/SurrenderOrders.cs");
            string selection = ReadRepo(root, "src/PlayerScope/PlayerRules/SurrenderSelection.cs");
            string flagEcho = ReadRepo(root, "src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/ActionFailureDiagnostics.FlagEcho.cs");

            Assert(orders.Contains("existing.IncludedTermsComplete != true ||", StringComparison.Ordinal) &&
                   orders.Contains("TryComputeClientEstimateTotals(existing", StringComparison.Ordinal) &&
                   orders.Contains("[ClientEstimate; native EngineFailureFlags authoritative]", StringComparison.Ordinal) &&
                   orders.Contains("NotEnoughWarScore: included cost", StringComparison.Ordinal) &&
                   orders.Contains("BetterPropositionPossible: WinnerWarScore", StringComparison.Ordinal) &&
                   !orders.Contains("remaining > 5m", StringComparison.Ordinal) &&
                   !orders.Contains("remaining < 0m", StringComparison.Ordinal) &&
                   orders.Contains("if (result == null || result.Succeeded || result.EngineFailureFlags == null || existing == null ||", StringComparison.Ordinal),
                "SurrenderOrders.cs must use pure [ClientEstimate] sums only on native failure without threshold checks.");

            Assert(selection.Contains("TryComputeClientEstimateTotals(draft", StringComparison.Ordinal) &&
                   selection.Contains("[ClientEstimate:", StringComparison.Ordinal) &&
                   !selection.Contains("> 5", StringComparison.Ordinal) &&
                   !selection.Contains("<= 5", StringComparison.Ordinal),
                "SurrenderSelection.cs must defer to native AvailableActions/FailureFlags without 5m wording.");

            Assert(flagEcho.Contains("(4096UL, \"BetterPropositionPossible\", \"native validator indicates a better proposition is possible", StringComparison.Ordinal),
                "ActionFailureDiagnostics.FlagEcho.cs bit 4096 legend must stay threshold-free.");
        });

        run("SR05-SocDiplo-4 (R14): SurrenderBalance stays unknown when incomplete, never synthesizes flags, and preserves native verdicts", () =>
        {
            // 1) Incomplete draft with stale balance fields injected must stay unknown.
            var incomplete = BuildForceDraftView(50m, 20m, 24m, "BetterPropositionPossible", complete: false);
            var spIncomplete = incomplete.Diplomacy.SurrenderPropositions[0];
            spIncomplete.TotalIncludedWarCostExact = 44m;
            spIncomplete.RemainingWarScoreExact = 6m;
            spIncomplete.BetterPropositionPossible = true;
            Assert(SurrenderBalance.FormatBalanceEcho(spIncomplete).Length == 0 &&
                   SurrenderBalance.FormatHeaderBalance(spIncomplete).Length == 0,
                "Incomplete draft must return empty balance echo/header even if stale fields are populated.");
            string statusIncomplete = SurrenderBalance.DraftStatus(incomplete, spIncomplete);
            Assert(statusIncomplete.Contains("Some included terms cannot be verified", StringComparison.Ordinal) &&
                   statusIncomplete.Contains("included cost unknown, unused margin unknown", StringComparison.Ordinal) &&
                   statusIncomplete.Contains("native FailureFlags=BetterPropositionPossible [4096] authoritative", StringComparison.Ordinal) &&
                   !statusIncomplete.Contains("44", StringComparison.Ordinal),
                $"Incomplete draft must keep total/margin unknown:\n{statusIncomplete}");

            // 2) Missing/None native FailureFlags must NOT synthesize BetterPropositionPossible or threshold claims.
            var noNativeFlag = BuildForceDraftView(50m, 20m, 24m, "None", submitAllowed: false, complete: true);
            string statusNoFlag = SurrenderBalance.DraftStatus(noNativeFlag, noNativeFlag.Diplomacy.SurrenderPropositions[0]);
            Assert(statusNoFlag.Contains("No enabled submission control.", StringComparison.Ordinal) &&
                   !statusNoFlag.Contains("BetterPropositionPossible", StringComparison.Ordinal) &&
                   !statusNoFlag.Contains("submit=true", StringComparison.Ordinal),
                $"Absent native refusal flag must not synthesize BetterPropositionPossible:\n{statusNoFlag}");

            // 3) Simulated tighter native threshold (5 -> 3): remaining=4 with native BetterPropositionPossible.
            var driftTight = BuildForceDraftView(50m, 20m, 26m, "BetterPropositionPossible", submitAllowed: false, complete: true);
            string statusDriftTight = SurrenderBalance.DraftStatus(driftTight, driftTight.Diplomacy.SurrenderPropositions[0]);
            Assert(statusDriftTight.Contains("native FailureFlags=BetterPropositionPossible [4096] authoritative", StringComparison.Ordinal) &&
                   statusDriftTight.Contains("[ClientEstimate]", StringComparison.Ordinal) &&
                   !statusDriftTight.Contains("> 5", StringComparison.Ordinal) &&
                   !statusDriftTight.Contains("<= 5", StringComparison.Ordinal),
                $"Tighter native threshold must never emit stale 5m text:\n{statusDriftTight}");

            // 4) Simulated native NotEnoughWarScore with positive client unused (remaining=5).
            var driftNotEnough = BuildForceDraftView(50m, 20m, 25m, "NotEnoughWarScore", submitAllowed: false, complete: true);
            string statusDriftNotEnough = SurrenderBalance.DraftStatus(driftNotEnough, driftNotEnough.Diplomacy.SurrenderPropositions[0]);
            Assert(statusDriftNotEnough.Contains("NotEnoughWarScore", StringComparison.Ordinal) &&
                   statusDriftNotEnough.Contains("[ClientEstimate]", StringComparison.Ordinal) &&
                   !statusDriftNotEnough.Contains("submit=true", StringComparison.Ordinal),
                $"Conflicting native NotEnoughWarScore must defer to native verdict:\n{statusDriftNotEnough}");

            // 5) Simulated relaxed native threshold (5 -> 10): remaining=8 while native allows submit.
            var driftRelax = BuildForceDraftView(50m, 20m, 22m, "None", submitAllowed: true, complete: true);
            string statusDriftRelax = SurrenderBalance.DraftStatus(driftRelax, driftRelax.Diplomacy.SurrenderPropositions[0]);
            Assert(statusDriftRelax.Contains("submit=true", StringComparison.Ordinal) &&
                   statusDriftRelax.Contains("[ClientEstimate]", StringComparison.Ordinal) &&
                   !statusDriftRelax.Contains("<= 5", StringComparison.Ordinal),
                $"Relaxed native threshold must allow submit without '<= 5' text:\n{statusDriftRelax}");

            // 6) Complete draft formats pure [ClientEstimate] totals with zero flag synthesis.
            var complete = BuildForceDraftView(50m, 20m, 24m, "BetterPropositionPossible", submitAllowed: false, complete: true);
            var spComplete = complete.Diplomacy.SurrenderPropositions[0];
            Assert(SurrenderBalance.FormatBalanceEcho(spComplete) == "WarScoreBalance=44/50 (unused=6) [ClientEstimate]",
                "FormatBalanceEcho must emit pure [ClientEstimate] totals without flag synthesis.");
            string header = SurrenderBalance.FormatHeaderBalance(spComplete);
            Assert(header.Contains("TotalCost=`44`", StringComparison.Ordinal) &&
                   header.Contains("WarScoreSlack=`6`", StringComparison.Ordinal) &&
                   header.Contains("[ClientEstimate]", StringComparison.Ordinal) &&
                   !header.Contains("BetterPropositionPossible", StringComparison.Ordinal),
                $"FormatHeaderBalance must omit synthesized flag, got: '{header}'");

            // 7) Seat isolation: counterparty private draft stays hidden.
            spComplete.EmpireToFill = 2;
            Assert(SurrenderBalance.DraftStatus(complete, spComplete).Length == 0,
                "DraftStatus must not expose another empire's private draft.");
        });

        run("SR05-SocDiplo-5: Owned SR-05 files obey line caps, pure LF, zero BOM, balanced delimiters, strict purity, and C# 7.3", () =>
        {
            string root = FindRepoRoot();
            var specs = new (string Rel, int Cap, bool RequireCSharp73)[]
            {
                ("src/PlayerScope/BridgeGuard/SurrenderWarScoreMath.cs", 980, true),
                ("src/HumankindLLMBridge/Extractors/LiveSurrender.cs", 960, true),
                ("src/HumankindLLMBridge/Orders/SurrenderOrders.cs", 980, true),
                ("src/PlayerScope/PlayerRules/SurrenderSelection.cs", 980, false),
                ("src/HumankindArena.CliHost/Panels/SurrenderBalance.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/ActionFailureDiagnostics.FlagEcho.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tests/SR05SocDiploTests.cs", 980, false)
            };

            foreach (var (rel, cap, require73) in specs)
            {
                string path = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(path);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not have a UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r'), $"{rel} must preserve pure LF line endings.");
                int lineCount = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lineCount <= cap, $"{rel} has {lineCount} lines (cap <= {cap}).");

                string codeOnly = StripCommentsAndStrings(raw);
                string commentsOnlyStripped = StripComments(raw);
                if (!rel.EndsWith("SR05SocDiploTests.cs", StringComparison.Ordinal))
                {
                    Assert(!Regex.IsMatch(codeOnly, @"\?\?\s*0\b"), $"{rel} contains forbidden '?? 0'.");
                    if (!rel.EndsWith("ActionFailureDiagnostics.FlagEcho.cs", StringComparison.Ordinal))
                        Assert(!Regex.IsMatch(codeOnly, @"=\s*-1\b"), $"{rel} contains forbidden '= -1'.");
                    Assert(!Regex.IsMatch(codeOnly, @"\?\?\s*int\.MaxValue\b"), $"{rel} contains forbidden '?? int.MaxValue'.");
                    Assert(!Regex.IsMatch(commentsOnlyStripped, @"\.GetValueOrDefault\(\s*\)"),
                        $"{rel} contains forbidden zero-arg '.GetValueOrDefault()'.");
                    Assert(!Regex.IsMatch(codeOnly, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}"),
                        $"{rel} contains empty silent catch block.");
                }
                if (require73)
                {
                    Assert(!codeOnly.Contains("is not ", StringComparison.Ordinal), $"{rel} violates C# 7.3 ('is not ').");
                    Assert(!codeOnly.Contains("float.IsFinite", StringComparison.Ordinal), $"{rel} violates net472 ('float.IsFinite').");
                }
                AssertBalancedDelimiters(rel, codeOnly);
            }
        });
    }

    private static EmpireCompleteHumanView BuildForceDraftView(
        decimal winnerWarScore,
        decimal includedDemandCost,
        decimal includedTerritoriesCost,
        string submitFlags,
        bool submitAllowed = false,
        bool? complete = true)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "sr05-game",
                LoadId = "sr05-load",
                Turn = 356,
                EmpireIndex = 1,
                SandboxFrame = 100,
                NumberOfMajorEmpires = 3,
                BridgeVersion = "0.6.20",
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 1 },
                    new() { EmpireIndex = 2 }
                }
            },
            Map = new MapVisionState
            {
                ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new() { TerritoryIndex = 10, Name = "AlphaTerr", OwnerEmpireIndex = 2 }
                }
            },
            Economy = new EconomyAndResourcesState { MoneyStock = 5000f, MoneyStockExact = 5000m },
            EraAndCulture = new EraAndCultureState(),
            Religion = new ReligionCompleteState(),
            Technology = new TechnologyCompleteState(),
            Military = new MilitaryCompleteState(),
            Settlements = new List<SettlementCompleteState>(),
            Diplomacy = new DiplomacyCompleteState()
        };

        view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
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
                new() { Action = "DeclareSurrender", IsAvailable = submitAllowed, CanAfford = submitAllowed, FailureFlags = submitFlags },
                new() { Action = "CancelSurrenderProposition", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
            }
        });

        view.Diplomacy.Demands.Add(new DemandDto
        {
            Index = 0,
            InitiatorEmpireIndex = 1,
            TargetEmpireIndex = 2,
            GrievanceType = "BorderViolation",
            Status = "Valid",
            TargetTerritoryIndex = 10,
            TargetGainType = "Territory",
            TargetGainParamName = "10",
            GrievanceCount = 2,
            TurnCreated = 330
        });

        view.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto
        {
            OfferReference = new string('b', 64),
            WinnerEmpireIndex = 1,
            LoserEmpireIndex = 2,
            EmpireToFill = 1,
            EditorSlot = "ForcedOtherToSurrenderProposition",
            ReceivesEdits = true,
            IncludedTermsComplete = complete,
            Status = "None",
            WinnerWarScore = (float)winnerWarScore,
            WinnerWarScoreExact = winnerWarScore,
            OverallDemandCost = (float)includedDemandCost,
            OverallDemandCostExact = includedDemandCost,
            IncludedDemandCost = (float)includedDemandCost,
            IncludedDemandCostExact = includedDemandCost,
            IncludedTerritoriesCost = (float)includedTerritoriesCost,
            IncludedTerritoriesCostExact = includedTerritoriesCost,
            MustIncludeDemands = false,
            SubmissionIncluded = false,
            SubmissionWarCost = 6f,
            SubmissionWarCostExact = 6m,
            SubmissionFailureFlags = "None",
            IncludedTerritoryIndices = new List<int> { 10 },
            TerritoryTerms = new List<SurrenderTerritoryTermDto>
            {
                new() { TerritoryIndex = 10, Included = true, WarCost = (float)includedTerritoriesCost, WarCostExact = includedTerritoriesCost, Connectivity = "Direct", FailureFlags = "None" }
            },
            DemandTerms = new List<SurrenderDemandTermDto>
            {
                new()
                {
                    DemandIndex = 0,
                    Included = true,
                    GrievanceType = "BorderViolation",
                    CurrentStatus = "Valid",
                    CurrentValidity = true,
                    DemandGainType = "Territory",
                    TargetTerritoryIndex = 10,
                    TargetGainParamName = "10",
                    NumberOfGrievances = 2,
                    WarCostPerGrievance = 10f,
                    WarCostPerGrievanceExact = 10m,
                    ClaimCreated = 330
                }
            }
        });
        return view;
    }

    private static string StripComments(string src)
    {
        var sb = new StringBuilder(src.Length);
        bool inStr = false, inVerbatim = false, inChar = false, inLine = false, inBlock = false;
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            char n = i + 1 < src.Length ? src[i + 1] : '\0';
            if (inLine) { if (c == '\n') { inLine = false; sb.Append(c); } continue; }
            if (inBlock) { if (c == '*' && n == '/') { inBlock = false; i++; } continue; }
            if (inVerbatim) { sb.Append(c); if (c == '"' && n == '"') { sb.Append(n); i++; } else if (c == '"') inVerbatim = false; continue; }
            if (inStr) { sb.Append(c); if (c == '\\' && n != '\0') { sb.Append(n); i++; } else if (c == '"') inStr = false; continue; }
            if (inChar) { sb.Append(c); if (c == '\\' && n != '\0') { sb.Append(n); i++; } else if (c == '\'') inChar = false; continue; }
            if (c == '/' && n == '/') { inLine = true; i++; continue; }
            if (c == '/' && n == '*') { inBlock = true; i++; continue; }
            if (c == '@' && n == '"') { inVerbatim = true; sb.Append(c).Append(n); i++; continue; }
            if (c == '"') { inStr = true; sb.Append(c); continue; }
            if (c == '\'') { inChar = true; sb.Append(c); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static string StripCommentsAndStrings(string src)
    {
        var sb = new StringBuilder(src.Length);
        bool inStr = false, inVerbatim = false, inChar = false, inLine = false, inBlock = false;
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            char n = i + 1 < src.Length ? src[i + 1] : '\0';
            if (inLine) { if (c == '\n') { inLine = false; sb.Append(c); } continue; }
            if (inBlock) { if (c == '*' && n == '/') { inBlock = false; i++; } continue; }
            if (inVerbatim) { if (c == '"' && n == '"') i++; else if (c == '"') inVerbatim = false; continue; }
            if (inStr) { if (c == '\\' && n != '\0') i++; else if (c == '"') inStr = false; continue; }
            if (inChar) { if (c == '\\' && n != '\0') i++; else if (c == '\'') inChar = false; continue; }
            if (c == '/' && n == '/') { inLine = true; i++; continue; }
            if (c == '/' && n == '*') { inBlock = true; i++; continue; }
            if (c == '@' && n == '"') { inVerbatim = true; i++; continue; }
            if (c == '"') { inStr = true; continue; }
            if (c == '\'') { inChar = true; continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static void AssertBalancedDelimiters(string rel, string code)
    {
        int braces = 0, parens = 0, brackets = 0;
        foreach (char c in code)
        {
            if (c == '{') braces++;
            else if (c == '}') braces--;
            else if (c == '(') parens++;
            else if (c == ')') parens--;
            else if (c == '[') brackets++;
            else if (c == ']') brackets--;
            Assert(braces >= 0 && parens >= 0 && brackets >= 0, $"{rel} has unmatched closing delimiter.");
        }
        Assert(braces == 0 && parens == 0 && brackets == 0, $"{rel} has unbalanced delimiters.");
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SR05-SocDiplo assertion failed: " + message);
    }
}
