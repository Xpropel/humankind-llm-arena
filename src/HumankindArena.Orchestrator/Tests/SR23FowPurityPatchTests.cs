using System;
using System.Collections.Generic;
using System.Reflection;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Llm;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-23 empirical 3.0 chars/token telemetry calibration tests:
/// - SR23-CT-1: ManualRepository.EstimateTokenWeight/EstimateTokens and both continuation estimators use exact rational 3.0 c/t ASCII + 0.7 tok/CJK with zero IEEE-754 ceiling drift
/// - SR23-CT-2: Runtime PromptBudgetPolicy caps (1.719 c/t: 981,348c / 1,203,509c) remain unchanged
/// </summary>
public static class SR23FowPurityPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR23-CT-1: Telemetry estimator is calibrated to exact rational 3.0 c/t non-CJK and 0.7 CJK with zero drift", () =>
        {
            Assert(ManualRepository.EstimateTokens(null) == 0 && ManualRepository.EstimateTokens(string.Empty) == 0,
                "Empty/null inputs must return 0.");
            Assert(ManualRepository.EstimateTokens("abc") == 1 &&
                   ManualRepository.EstimateTokens("abcd") == 2 &&
                   ManualRepository.EstimateTokens(new string('a', 33)) == 11 &&
                   ManualRepository.EstimateTokens(new string('a', 300)) == 100 &&
                   ManualRepository.EstimateTokens(new string('a', 120_000)) == 40_000,
                "ASCII token estimates must follow exact 3.0 chars/token ceiling without IEEE-754 drift.");
            Assert(ManualRepository.EstimateTokenWeight(new string('汉', 10)) == 7.0 &&
                   ManualRepository.EstimateTokens(new string('汉', 10)) == 7 &&
                   Math.Abs(ManualRepository.EstimateTokenWeight("汉a") - (31.0 / 30.0)) < 1e-12 &&
                   ManualRepository.EstimateTokens("汉a") == 2,
                "CJK (0.7) and mixed rational weights mismatch.");

            for (int n = 1; n <= 1000; n++)
            {
                int expected = (n + 2) / 3;
                int actual = ManualRepository.EstimateTokens(new string('x', n));
                Assert(actual == expected, $"Drift at len={n}: expected {expected}, got {actual}.");
            }

            // Both continuation estimators must agree exactly on a multi-message fixture whose separator count hits multiples of 3.
            var msgs = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn1" }
            };
            long expCjk = 0L;
            long expNonCjk = 0L;
            for (int i = 0; i < 33; i++)
            {
                string body = new string('a', 32) + (i % 3 == 0 ? "汉" : "z");
                msgs.Add(new LlmChatMessage { Role = "tool", Content = body });
                ManualRepository.AddTokenCounts("tool", ref expCjk, ref expNonCjk); expNonCjk++;
                ManualRepository.AddTokenCounts(body, ref expCjk, ref expNonCjk); expNonCjk++;
            }
            int expectedCont = ManualRepository.CeilingFromCounts(expCjk, expNonCjk);

            var compactorEst = typeof(ToolOutputContinuationCompactor).GetMethod(
                "EstimateContinuationTokens", BindingFlags.NonPublic | BindingFlags.Static);
            var enricherEst = typeof(ContinuationPromptBudget).GetMethod(
                "EstimateTokens", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(compactorEst != null && enricherEst != null, "Missing continuation token estimator method.");

            int actualCompactor = (int)compactorEst!.Invoke(null, new object[] { msgs })!;
            int actualEnricher = (int)enricherEst!.Invoke(null, new object[] { msgs })!;
            Assert(actualCompactor == expectedCont && actualEnricher == expectedCont,
                $"Continuation estimator drift: expected={expectedCont}, compactor={actualCompactor}, enricher={actualEnricher}.");
        });

        run("SR23-CT-2: Runtime PromptBudgetPolicy hard char caps remain unchanged at 1.719 c/t", () =>
        {
            var hc = PromptBudgetPolicy.HighCapacity1M70;
            Assert(hc.TargetUserPromptChars == 420_000 && hc.ContinuationHardBudgetChars == 980_000,
                $"HighCapacity1M70 changed unexpectedly: {hc.TargetUserPromptChars}/{hc.ContinuationHardBudgetChars}.");

            var p1214 = PromptBudgetPolicy.FromDynamicProfileBudget(1_000_000, 0.70, true, 393_216, 36_000);
            var pQwen = PromptBudgetPolicy.FromDynamicProfileBudget(1_000_000, 0.70, true, 262_144, 36_000);
            Assert(p1214.TargetUserPromptChars == 420_578 && p1214.ContinuationHardBudgetChars == 981_348,
                $"1214 runtime policy changed unexpectedly: {p1214.TargetUserPromptChars}/{p1214.ContinuationHardBudgetChars}.");
            Assert(pQwen.TargetUserPromptChars == 515_789 && pQwen.ContinuationHardBudgetChars == 1_203_509,
                $"qwen4-max runtime policy changed unexpectedly: {pQwen.TargetUserPromptChars}/{pQwen.ContinuationHardBudgetChars}.");
        });
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
