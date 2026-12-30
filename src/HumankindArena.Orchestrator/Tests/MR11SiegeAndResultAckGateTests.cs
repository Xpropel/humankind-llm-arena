using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-11 Alpha verification suite (Block B — Multi-Turn City Siege + PresentationBattle ResultAck Gate + BattleAckShimModels Split):
/// 1) Speed-scaled MilitiaFatigueMax, TurnsUntilMilitiaLoss ceiling math, and SiegeAssaultReason OR-branches
/// 2) IsCityBreached / MilitiaFatigueMaxSpeedScaled / SiegeAssaultReason / TurnsUntilMilitiaLoss defaults, participant-only clearing &amp; CloneSiegeDto mirror
/// 3) BattleAckShimModels / BattleAckShimPlanner split (&lt;= 380L each) &amp; MR10 P2-1 closure (_order132..138 per-load reset parity)
/// 4) PresentationBattleResultAckGatePatch Harmony TargetMethod safety, Normal-mode pass-through, Order 137 State 17 lock, and Order 143 bypass guard
/// 5) Line caps, CaptureDiagnostics wiring, and strict C# 7.3 / net472 / netstandard2.0 hygiene
/// </summary>
public static class MR11SiegeAndResultAckGateTests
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

        static string StripCommentsAndStrings(string source) =>
            Regex.Replace(
                source,
                @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
                string.Empty,
                RegexOptions.Singleline);

        run("MR11-01: MilitiaFatigueMax speed scaling, TurnsUntilMilitiaLoss ceiling math, and SiegeAssaultReason branches", () =>
        {
            Assert(SiegeSummaryDto.ComputeSpeedScaledMilitiaFatigueMax(0.5m) == 50f, "0.5x speed must yield cap 50.");
            Assert(SiegeSummaryDto.ComputeSpeedScaledMilitiaFatigueMax(0.67m) == 67f, "0.67x speed must yield cap 67.");
            Assert(SiegeSummaryDto.ComputeSpeedScaledMilitiaFatigueMax(1.0m) == 100f, "1.0x speed must yield cap 100.");
            Assert(SiegeSummaryDto.ComputeSpeedScaledMilitiaFatigueMax(1.5m) == 150f, "1.5x speed must yield cap 150.");
            Assert(SiegeSummaryDto.ComputeSpeedScaledMilitiaFatigueMax(2.0m) == 200f, "2.0x speed must yield cap 200.");
            Assert(SiegeSummaryDto.ComputeSpeedScaledMilitiaFatigueMax(null) == null, "Null speed multiplier must fail closed to null.");
            Assert(SiegeSummaryDto.ComputeSpeedScaledMilitiaFatigueMax(0m) == null, "Zero speed multiplier must fail closed to null.");
            Assert(SiegeSummaryDto.ComputeSpeedScaledMilitiaFatigueMax(-1m) == null, "Negative speed multiplier must fail closed to null.");

            Assert(SiegeSummaryDto.ComputeTurnsUntilMilitiaLoss(67f, 20f) == 4, "stock=67, net=20 must yield ceiling 4 turns.");
            Assert(SiegeSummaryDto.ComputeTurnsUntilMilitiaLoss(60f, 20f) == 3, "stock=60, net=20 must yield exact 3 turns.");
            Assert(SiegeSummaryDto.ComputeTurnsUntilMilitiaLoss(0f, 20f) == 0, "stock=0, net=20 must yield 0 turns.");
            Assert(SiegeSummaryDto.ComputeTurnsUntilMilitiaLoss(67f, 0f) == null, "net=0 must yield null turns.");
            Assert(SiegeSummaryDto.ComputeTurnsUntilMilitiaLoss(67f, -5f) == null, "negative net must yield null turns.");
            Assert(SiegeSummaryDto.ComputeTurnsUntilMilitiaLoss(-1f, 20f) == null, "negative stock must yield null turns.");
            Assert(SiegeSummaryDto.ComputeTurnsUntilMilitiaLoss(null, 20f) == null, "null stock must yield null turns.");
            Assert(SiegeSummaryDto.ComputeTurnsUntilMilitiaLoss(67f, null) == null, "null net must yield null turns.");
            Assert(SiegeSummaryDto.ComputeTurnsUntilMilitiaLoss(float.NaN, 10f) == null, "NaN stock must yield null turns.");
            Assert(SiegeSummaryDto.ComputeTurnsUntilMilitiaLoss(10f, float.PositiveInfinity) == null, "Infinite net must yield null turns.");

            Assert(SiegeSummaryDto.FormatSiegeAssaultReason(null, true, 1, true) == null, "null canLaunchAssault must yield null reason.");
            Assert(SiegeSummaryDto.FormatSiegeAssaultReason(false, false, 0, false) == "blocked:not_attacker", "defender blocked reason mismatch.");
            Assert(SiegeSummaryDto.FormatSiegeAssaultReason(false, true, 0, false) == "blocked:no_engines_unbreached_no_land_or_artillery", "besieger blocked reason mismatch.");
            Assert(SiegeSummaryDto.FormatSiegeAssaultReason(true, true, 2, false) == "allowed:engines=2", "engines-only allowed reason mismatch.");
            Assert(SiegeSummaryDto.FormatSiegeAssaultReason(true, true, 0, true) == "allowed:breached", "breached-only allowed reason mismatch.");
            Assert(SiegeSummaryDto.FormatSiegeAssaultReason(true, true, 2, true) == "allowed:engines=2+breached", "combined allowed reason mismatch.");
            Assert(SiegeSummaryDto.FormatSiegeAssaultReason(true, true, 0, false) == "allowed:land/CanBreach/Artillery", "land/CanBreach/Artillery allowed reason mismatch.");
        });

        run("MR11-02: IsCityBreached and new siege fields default to null, stay participant-only, and mirror in CloneSiegeDto", () =>
        {
            var blank = new SiegeSummaryDto();
            Assert(blank.IsCityBreached == null &&
                   blank.MilitiaFatigueMax == null &&
                   blank.MilitiaFatigueMaxSpeedScaled == null &&
                   blank.SiegeAssaultReason == null &&
                   blank.TurnsUntilMilitiaLoss == null,
                "All MR-11 SiegeSummaryDto fields must default to null (fail-closed).");

            string root = FindRepoRoot();
            string merge = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SiegeDataMerge.cs"));
            string facts = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SiegeStateFacts.cs"));

            Assert(merge.Contains("GetMaximumMilitiaFatigueStock", StringComparison.Ordinal) &&
                   merge.Contains("GameSpeedController", StringComparison.Ordinal) &&
                   merge.Contains("CurrentGameSpeedDefinition", StringComparison.Ordinal) &&
                   merge.Contains("DefaultGameSpeedMultiplier", StringComparison.Ordinal) &&
                   merge.Contains("ComputeSpeedScaledMilitiaFatigueMax", StringComparison.Ordinal) &&
                   !merge.Contains("MilitiaFatigueMax = NativeValue.Number(SiegeInfo.MilitiaFatigueMax)", StringComparison.Ordinal),
                "SiegeDataMerge.cs must compute MilitiaFatigueMax from live game speed / native method and drop static SiegeInfo.MilitiaFatigueMax.");

            Assert(merge.Contains("IsCityBreached", StringComparison.Ordinal) &&
                   merge.Contains("DepartmentOfTheInterior", StringComparison.Ordinal) &&
                   merge.Contains("TryReadIsCityBreached(settlementGuid)", StringComparison.Ordinal) &&
                   merge.Contains("ComputeTurnsUntilMilitiaLoss", StringComparison.Ordinal) &&
                   merge.Contains("FormatSiegeAssaultReason", StringComparison.Ordinal),
                "SiegeDataMerge.cs must invoke DepartmentOfTheInterior.IsCityBreached and populate reason/ETA for participants.");

            int gateIdx = merge.IndexOf("if (!BridgeViewerSafetyRules.CanExposeSiegeFullFields(viewerRole))", StringComparison.Ordinal);
            Assert(gateIdx > 0, "Non-participant clearing gate missing in SiegeDataMerge.cs.");
            string gateBlock = merge.Substring(gateIdx, Math.Min(900, merge.Length - gateIdx));
            Assert(gateBlock.Contains("dto.MilitiaFatigueMax = null;", StringComparison.Ordinal) &&
                   gateBlock.Contains("dto.MilitiaFatigueMaxSpeedScaled = dto.IsCityBreached = null;", StringComparison.Ordinal) &&
                   gateBlock.Contains("dto.SiegeAssaultReason = null;", StringComparison.Ordinal) &&
                   gateBlock.Contains("dto.TurnsUntilMilitiaLoss = null;", StringComparison.Ordinal),
                "Non-participant gate in SiegeDataMerge.cs must clear all MR-11 siege fields to null.");

            Assert(facts.Contains("MilitiaFatigueMaxSpeedScaled = source.MilitiaFatigueMaxSpeedScaled,", StringComparison.Ordinal) &&
                   facts.Contains("IsCityBreached = source.IsCityBreached,", StringComparison.Ordinal) &&
                   facts.Contains("SiegeAssaultReason = source.SiegeAssaultReason,", StringComparison.Ordinal) &&
                   facts.Contains("TurnsUntilMilitiaLoss = source.TurnsUntilMilitiaLoss,", StringComparison.Ordinal),
                "SiegeStateFacts.CloneSiegeDto must mirror all four MR-11 siege fields.");
        });

        run("MR11-03: BattleAckShimModels split preserves API and ZeroRenderBattleAckShim resets _order132..138 on load switch", () =>
        {
            Assert(BattleAckShimConstants.StateSiegeContinued == 20, "StateSiegeContinued must remain 20.");
            var plan = BattleAckShimPlanner.Plan(
                "g1", "l1",
                new List<BattleAckBattleSnapshot>
                {
                    new BattleAckBattleSnapshot
                    {
                        BattleGuid = 5064UL,
                        BattleState = BattleAckShimConstants.StateResultAcknowledge,
                        CurrentRound = 12,
                        MajorEmpires = new List<BattleAckEmpireSnapshot>
                        {
                            new BattleAckEmpireSnapshot { EmpireIndex = 0, IsControlledByHuman = true, HasAcknowledged = false, IsParticipant = true }
                        }
                    }
                },
                new List<BattleAckSessionMemberSnapshot>(),
                new BattleAckPlanOptions { IsZeroRenderOrHeadless = true, AutoAckBattleResult = true, AutoAckBattleResultDelayMs = 0 },
                1000L,
                new Dictionary<BattleAckDedupKey, long>(),
                new Dictionary<BattleAckOrderKey, long>(),
                new Dictionary<BattleAckBattleStateKey, long>());
            Assert(plan.Orders.Count == 1 && plan.Orders[0].OrderId == BattleAckShimConstants.OrderIdResultAck,
                "Split BattleAckShimPlanner must continue emitting Order 137 in State 17.");

            string root = FindRepoRoot();
            string shim = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "ZeroRenderBattleAckShim.cs"));
            int scopeIdx = shim.IndexOf("if (resetOrder153Scope)", StringComparison.Ordinal);
            Assert(scopeIdx > 0, "Load-switch reset block missing in ZeroRenderBattleAckShim.cs.");
            string resetBlock = shim.Substring(scopeIdx, Math.Min(1400, shim.Length - scopeIdx));
            foreach (string stmt in new[]
            {
                "_order132Count = 0;",
                "_order134Count = 0;",
                "_order135Count = 0;",
                "_order137Count = 0;",
                "_order138Count = 0;",
                "_order153Count = 0;",
                "_state17SeenCount = 0;",
                "_lastState17SeenUtcMs = null;",
                "PresentationBattleResultAckGatePatch.ResetLogLatch();"
            })
            {
                Assert(resetBlock.Contains(stmt, StringComparison.Ordinal),
                    $"Load-switch reset block in ZeroRenderBattleAckShim.cs must contain '{stmt}'.");
            }

            Assert(shim.Contains("internal static bool ShouldSuppressPresentationResultAck()", StringComparison.Ordinal) &&
                   shim.Contains("!AutoAckBattleResult || AutoAckBattleResultDelayMs > 0", StringComparison.Ordinal),
                "ZeroRenderBattleAckShim.ShouldSuppressPresentationResultAck must gate strictly on !AutoAckBattleResult || DelayMs > 0.");
        });

        run("MR11-04: PresentationBattleResultAckGatePatch stays Normal-mode pass-through and Order 143 guard remains intact", () =>
        {
            string root = FindRepoRoot();
            string patch = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Patches", "PresentationBattleResultAckGatePatch.cs"));
            string patchCode = StripCommentsAndStrings(patch);
            string orders = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "PlayerBattleOrders.cs"));

            Assert(patch.Contains("[HarmonyPatch]", StringComparison.Ordinal) &&
                   patch.Contains("private static MethodBase TargetMethod()", StringComparison.Ordinal) &&
                   patch.Contains("private static bool Prepare()", StringComparison.Ordinal) &&
                   patch.Contains("Amplitude.Mercury.Presentation.PresentationBattle", StringComparison.Ordinal) &&
                   patch.Contains("OnBattleResultAcknowledge", StringComparison.Ordinal) &&
                   patch.Contains("typeof(BattleReportAction).MakeByRefType()", StringComparison.Ordinal),
                "PresentationBattleResultAckGatePatch must use safe reflection TargetMethod() + Prepare() without raw typeof crash.");

            Assert(patchCode.Contains("RenderModeController.IsZeroRender ||", StringComparison.Ordinal) &&
                   patchCode.Contains("RenderModeController.Mode == RenderExecutionMode.PureSandboxHeadless", StringComparison.Ordinal) &&
                   patchCode.Contains("ZeroRenderBattleAckShim.ShouldSuppressPresentationResultAck()", StringComparison.Ordinal) &&
                   patchCode.Contains("return true;", StringComparison.Ordinal) &&
                   patchCode.Contains("return false;", StringComparison.Ordinal) &&
                   !patchCode.Contains("PostOrder", StringComparison.Ordinal) &&
                   !patchCode.Contains("OrderBattleUnitActionAcknowledge", StringComparison.Ordinal) &&
                   !patchCode.Contains("OrderBattleUnitActionServerAcknowledge", StringComparison.Ordinal),
                "PresentationBattleResultAckGatePatch must pass through in Normal mode, suppress only via shim predicate, and never post orders.");

            Assert(patch.Contains("CaptureDiagnostics.Unavailable();", StringComparison.Ordinal) &&
                   patch.Contains("LoggedBattleGuids.Add(battleGuid)", StringComparison.Ordinal),
                "PresentationBattleResultAckGatePatch must log once per battleGuid and avoid silent catches.");

            Assert(orders.Contains("assaultPosition", StringComparison.Ordinal) &&
                   orders.Contains("assaultDirection", StringComparison.Ordinal) &&
                   orders.Contains("assaultRole", StringComparison.Ordinal) &&
                   orders.Contains("LiveSiegeLaunchAllowed", StringComparison.Ordinal),
                "PlayerBattleOrders.cs must retain full OrderBattleLaunchCityAssault (143) bypass guard.");
        });

        run("MR11-05: MR-11 files respect strict line caps and C# 7.3 / net472 / netstandard2.0 hygiene", () =>
        {
            string root = FindRepoRoot();
            var caps = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["src/HumankindArena.Contracts/SettlementStateModels.cs"] = 1000,
                ["src/HumankindArena.Contracts/BattleAckShimModels.cs"] = 380,
                ["src/HumankindArena.Contracts/BattleAckShimPlanner.cs"] = 380,
                ["src/HumankindLLMBridge/Extractors/SiegeDataMerge.cs"] = 980,
                ["src/HumankindLLMBridge/Extractors/SiegeStateFacts.cs"] = 1000,
                ["src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs"] = 960,
                ["src/HumankindLLMBridge/Patches/PresentationBattleResultAckGatePatch.cs"] = 200,
                ["src/HumankindLLMBridge/Orders/PlayerBattleOrders.cs"] = 980,
                ["src/HumankindArena.Orchestrator/Tests/MR11SiegeAndResultAckGateTests.cs"] = 500
            };

            foreach (var kv in caps)
            {
                string raw = File.ReadAllText(Path.Combine(root, kv.Key.Replace('/', Path.DirectorySeparatorChar)));
                int lines = raw.Split('\n').Length;
                Assert(lines <= kv.Value, $"{kv.Key} exceeds cap {kv.Value} (got {lines}).");
                string code = StripCommentsAndStrings(raw);
                Assert(!code.Contains("float.IsFinite", StringComparison.Ordinal),
                    $"{kv.Key} must not use float.IsFinite.");
                Assert(!code.Contains("is not ", StringComparison.Ordinal),
                    $"{kv.Key} must not use C# 9 'is not' pattern.");
                if (kv.Key.StartsWith("src/HumankindLLMBridge/", StringComparison.Ordinal) ||
                    kv.Key.StartsWith("src/HumankindArena.Contracts/", StringComparison.Ordinal))
                {
                    Assert(!Regex.IsMatch(code, @"(?m)^\s*namespace\s+[^\s;{]+\s*;") &&
                           !Regex.IsMatch(code, @"\bnew\s*\(\s*\)") &&
                           !Regex.IsMatch(code, @"\[\s*\^\d+\s*\]") &&
                           !Regex.IsMatch(code, @"\bswitch\s*\{"),
                        $"{kv.Key} must stay strict C# 7.3 compatible.");
                }
            }
        });
    }
}
