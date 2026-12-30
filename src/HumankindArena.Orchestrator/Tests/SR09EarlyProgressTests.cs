using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-09 suite (SR07-P2-1 TryDetachment / off-sync fallback, R01 DepositOrders read-only audit,
/// and MetaEraEconomyExtractor readiness):
/// - SR09-1: SnapshotSyncHook keeps [ThreadStatic] _inOffSyncFallbackCapture and exposes
///   IsOffSyncFallbackCaptureActive; SettlementExpansion.TryDetachment distinguishes
///   off_sync_fallback_active from sync_dispatch_failed without leaking identifiers.
/// - SR09-2: R01 DepositOrders.cs audit — Population buyout path, dual channel gates,
///   sync-thread OutpostPurchase.Review, concrete failure reasons, and R15Timing metadata.
/// - SR09-3: MetaEraEconomyExtractor.cs keeps SR-08 B5 orphan-lock scan on NextFactionInfo == null,
///   NextFactionChoiceDto forwarding, HaveGodAccess resource gate, and MerchantAffinityInfo status.
/// - SR09-4: Line caps, pure LF, zero UTF-8 BOM, lexical brace balance, and strict-gate purity.
/// </summary>
public static class SR09EarlyProgressTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR09-1: SR07-P2-1 distinguishes off_sync_fallback_active from sync_dispatch_failed with [ThreadStatic] guard", () =>
        {
            string hookSrc = ReadRepo("src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs");
            Assert(hookSrc.Contains("[ThreadStatic]\n        private static bool _inOffSyncFallbackCapture;", StringComparison.Ordinal) &&
                   hookSrc.Contains("internal static bool IsOffSyncFallbackCaptureActive => _inOffSyncFallbackCapture;", StringComparison.Ordinal),
                "SnapshotSyncHook.LateUpdate.cs must keep [ThreadStatic] _inOffSyncFallbackCapture and expose IsOffSyncFallbackCaptureActive.");
            Assert(hookSrc.Contains("if (_shutdown || !SandboxManager.IsStarted || _inOffSyncFallbackCapture)", StringComparison.Ordinal) &&
                   hookSrc.Contains("off-sync fallback capture active.", StringComparison.Ordinal),
                "TryExecuteOnSandboxSyncThread must keep its deadlock-prevention skip during off-sync fallback capture.");

            string expandSrc = ReadRepo("src/HumankindLLMBridge/Extractors/SettlementExpansion.cs");
            int start = expandSrc.IndexOf("internal static bool TryDetachment(", StringComparison.Ordinal);
            int end = expandSrc.IndexOf("internal static bool TryAttachment(", StringComparison.Ordinal);
            Assert(start >= 0 && end > start, "Could not locate TryDetachment slice.");
            string detachBody = expandSrc.Substring(start, end - start);
            Assert(detachBody.Contains("SnapshotSyncHook.IsOffSyncFallbackCaptureActive", StringComparison.Ordinal) &&
                   detachBody.Contains("\"off_sync_fallback_active\"", StringComparison.Ordinal) &&
                   detachBody.Contains("\"sync_dispatch_failed\"", StringComparison.Ordinal),
                "TryDetachment must distinguish off_sync_fallback_active from sync_dispatch_failed.");
            Assert(!detachBody.Contains("seat +", StringComparison.Ordinal) &&
                   !detachBody.Contains("city +", StringComparison.Ordinal) &&
                   !detachBody.Contains("index +", StringComparison.Ordinal) &&
                   !detachBody.Contains(".Message", StringComparison.Ordinal),
                "TryDetachment guard warnings must leak zero seat/GUID/territory/message details.");
        });

        run("SR09-2: R01 DepositOrders preserves Population buyout channel, sync review, concrete reasons, and R15Timing", () =>
        {
            string src = ReadRepo("src/HumankindLLMBridge/Orders/DepositOrders.cs");
            string forbiddenBuyout = "OrderBuyout" + "ConstructionByGuid";
            Assert(!src.Contains(forbiddenBuyout, StringComparison.Ordinal),
                "DepositOrders.cs must never post unreviewed " + forbiddenBuyout + ".");
            Assert(src.Contains("OrderBuyoutAvailableConstructionWithPopulation", StringComparison.Ordinal) &&
                   src.Contains("PopulateDepositDevelopmentOptions", StringComparison.Ordinal) &&
                   src.Contains("OutpostPurchase.Review(", StringComparison.Ordinal) &&
                   src.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                "DepositOrders.cs lost Population buyout or sync-thread review path.");
            Assert(Regex.Matches(src, @"IsDirectBuyoutChannelAllowedOnLiveSettlement\(").Count == 2,
                "DepositOrders.cs must enforce IsDirectBuyoutChannelAllowedOnLiveSettlement on both review and non-review paths.");
            foreach (string reason in new[]
            {
                "DepositTurnOrOwnerMismatch:",
                "DepositOptionNotFound:",
                "DepositReviewChanged:",
                "DepositSyncDispatchUnavailable:",
                "[R15Timing: quoteMs=",
                "unknown/verify"
            })
            {
                Assert(src.Contains(reason, StringComparison.Ordinal),
                    $"DepositOrders.cs missing diagnostic token '{reason}'.");
            }
        });

        run("SR09-3: MetaEraEconomyExtractor retains SR-08 B5 orphan scan, NextFactionChoice, HaveGodAccess, and Merchant status", () =>
        {
            string src = ReadRepo("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs");
            int lockIdx = src.IndexOf("CultureReadings.ReadCultureLocks(view);", StringComparison.Ordinal);
            int elseIdx = src.IndexOf("else if (me.EmpireIndex==view.Meta.EmpireIndex)", StringComparison.Ordinal);
            int orphanIdx = elseIdx >= 0
                ? src.IndexOf("CultureReadings.ReadOwnOrphanedCultureLocks(view);", elseIdx, StringComparison.Ordinal)
                : -1;
            Assert(lockIdx > 0 && elseIdx > lockIdx && orphanIdx > elseIdx && orphanIdx - elseIdx < 240,
                "MetaEraEconomyExtractor lost SR-08 B5 orphan-lock scan when NextFactionInfo == null.");
            Assert(src.Contains("NextFactionChoice = new NextFactionChoiceDto", StringComparison.Ordinal) &&
                   src.Contains("me.MerchantAffinityInfo.IsCurrentlyActive", StringComparison.Ordinal) &&
                   src.Contains("if (resDto.HaveGodAccess==true)", StringComparison.Ordinal),
                "MetaEraEconomyExtractor lost NextFactionChoiceDto, MerchantAffinityInfo, or HaveGodAccess guard.");
            int godGateIdx = src.IndexOf("if (resDto.HaveGodAccess==true)", StringComparison.Ordinal);
            int effectsIdx = src.IndexOf("PopulateResourceEffects(resDto);", StringComparison.Ordinal);
            Assert(godGateIdx > 0 && effectsIdx > godGateIdx,
                "PopulateResourceEffects must remain strictly after HaveGodAccess gating.");
        });

        run("SR09-4: Line caps, pure LF, zero UTF-8 BOM, lexical brace balance, and strict-gate purity", () =>
        {
            var caps = new (string Rel, int MaxLines)[]
            {
                ("src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs", 900),
                ("src/HumankindLLMBridge/Extractors/SettlementExpansion.cs", 450),
                ("src/HumankindLLMBridge/Orders/DepositOrders.cs", 300),
                ("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs", 970),
                ("src/HumankindArena.CliHost/Panels/AffinityChoicePanel.cs", 150),
                ("src/HumankindArena.Orchestrator/Tests/SR09EarlyProgressTests.cs", 1000)
            };
            string root = FindRepoRoot();
            string secretPrefix = "sk-" + "st-";
            string nullZeroFallback = "??" + " 0";
            string nullMaxFallback = "??" + " int.MaxValue";
            string zeroArgDefault = "GetValueOr" + "Default()";
            var negOneAssign = new Regex(@"(?<![=!<>])=\s*-1\b", RegexOptions.CultureInvariant);
            var emptyCatch = new Regex(@"\bcatch\s*\{\s*\}", RegexOptions.CultureInvariant);

            foreach (var (rel, maxLines) in caps)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                Assert(Array.IndexOf(bytes, (byte)'\r') < 0, $"{rel} must preserve pure LF line endings.");
                string text = File.ReadAllText(full);
                string[] lines = text.TrimEnd('\n').Split('\n');
                Assert(lines.Length <= maxLines, $"{rel} has {lines.Length} lines (cap {maxLines}).");
                Assert(CountBracesLexically(text) == 0, $"{rel} has unbalanced braces.");
                Assert(!text.Contains(nullZeroFallback, StringComparison.Ordinal) &&
                       !text.Contains(nullMaxFallback, StringComparison.Ordinal) &&
                       !text.Contains(zeroArgDefault, StringComparison.Ordinal) &&
                       !text.Contains(secretPrefix, StringComparison.Ordinal) &&
                       !emptyCatch.IsMatch(text) &&
                       !negOneAssign.IsMatch(text),
                    $"{rel} violated strict purity gate.");
            }
        });

        run("SR09-5: SR08-BF#1 Militarist raise-militia clarifies full Population cost vs remaining city pop", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "sr09-bf1",
                    LoadId = "load-1",
                    Turn = 297,
                    SandboxFrame = 800,
                    EmpireIndex = 0,
                    BridgeVersion = "0.6.20"
                },
                EraAndCulture = new EraAndCultureState
                {
                    AffinityOrientation = "Warmonger",
                    CurrentEraIndex = 5,
                    AffinityTargets = new AffinityChoiceSet
                    {
                        ViewerEmpireIndex = 0,
                        Turn = 297,
                        SandboxFrame = 800,
                        Ability = AffinityChoices.Militarist,
                        Targets = new List<AffinityChoice>
                        {
                            new() { TargetId = 6350, FailureFlags = "None", CooldownTurns = 0, PopulationCost = 7m }
                        }
                    }
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new() { SettlementGuid = 6350, Name = "Cahokia", Status = "City", Population = 8f }
                }
            };
            var q = view.EraAndCulture.AffinityTargets.Targets[0];
            string cahokia = AffinityChoicePanel.Describe(view, q);
            Assert(cahokia.Contains("costs 7 Population (city now 8 -> 1 remaining)", StringComparison.Ordinal) &&
                   !cahokia.Contains("cost 1", StringComparison.Ordinal),
                "Cahokia raise-militia readout remained ambiguous:\n" + cahokia);

            view.Settlements[0].Population = 4f;
            q.PopulationCost = 4m;
            Assert(AffinityChoicePanel.Describe(view, q).Contains("after cost 0, would leave no population", StringComparison.Ordinal),
                "Exact-zero post-cost pinned wording broke.");

            view.Settlements[0].Population = 3f;
            q.PopulationCost = 7m;
            Assert(AffinityChoicePanel.Describe(view, q).Contains("costs 7 Population (city now 3, short by 4)", StringComparison.Ordinal),
                "Shortfall wording mismatch.");
        });
    }

    private static string ReadRepo(string rel) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar)));

    private static int CountBracesLexically(string s)
    {
        int i = 0;
        int n = s.Length;
        int depth = 0;
        var interpStack = new Stack<(bool Verbatim, int EnterDepth)>();
        void ScanInterpolatedText(bool verbatim)
        {
            while (i < n)
            {
                char ch = s[i];
                if (ch == '{')
                {
                    if (i + 1 < n && s[i + 1] == '{') i += 2;
                    else { interpStack.Push((verbatim, depth)); depth++; i++; return; }
                }
                else if (ch == '}')
                {
                    if (i + 1 < n && s[i + 1] == '}') i += 2;
                    else i++;
                }
                else if (ch == '"')
                {
                    if (verbatim && i + 1 < n && s[i + 1] == '"') i += 2;
                    else { i++; return; }
                }
                else if (!verbatim && ch == '\\') i += 2;
                else i++;
            }
        }
        while (i < n)
        {
            char c = s[i];
            if (c == '/' && i + 1 < n && s[i + 1] == '/') { while (i < n && s[i] != '\n') i++; }
            else if (c == '/' && i + 1 < n && s[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < n && !(s[i] == '*' && s[i + 1] == '/')) i++;
                i += 2;
            }
            else if ((c == '$' && i + 1 < n && s[i + 1] == '"') ||
                     (c == '$' && i + 2 < n && s[i + 1] == '@' && s[i + 2] == '"') ||
                     (c == '@' && i + 2 < n && s[i + 1] == '$' && s[i + 2] == '"'))
            {
                bool verbatim = (i + 1 < n && s[i + 1] == '@') || c == '@';
                i += verbatim ? 3 : 2;
                ScanInterpolatedText(verbatim);
            }
            else if (c == '@' && i + 1 < n && s[i + 1] == '"')
            {
                i += 2;
                while (i < n)
                {
                    if (s[i] == '"') { if (i + 1 < n && s[i + 1] == '"') i += 2; else { i++; break; } }
                    else i++;
                }
            }
            else if (c == '"' || c == '\'')
            {
                char q = c;
                i++;
                while (i < n) { if (s[i] == '\\') i += 2; else if (s[i] == q) { i++; break; } else i++; }
            }
            else if (c == '{') { depth++; i++; }
            else if (c == '}')
            {
                depth--;
                i++;
                if (interpStack.Count > 0 && depth == interpStack.Peek().EnterDepth)
                    ScanInterpolatedText(interpStack.Pop().Verbatim);
            }
            else i++;
        }
        return interpStack.Count == 0 ? depth : depth + interpStack.Count;
    }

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
        if (!condition)
            throw new InvalidOperationException("SR09EarlyProgress assertion failed: " + message);
    }
}
