using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-16 off-sync marshaling hardening &amp; adopt_religion / upgrade_outpost end-to-end readiness suite:
/// - SR16-1: Pins Sandbox sync-thread marshaling with IsOffSyncFallbackCaptureActive non-dropping
///   fallback on TryGetMilitaristRaiseMilitiaDiagnostics, TryGetExpansionistAnnexDiagnostics, and
///   ReadDepositInvestmentSocProg (MiInvestorGlobalFailuresSocProg / MiInvestorPerDepositSocProg).
/// - SR16-2: Verifies end-to-end wiring for adopt_religion and upgrade_outpost across extractor,
///   evaluator, translator, SimulationOrderToolHandler (paired action_views + IsNextFrameOrder),
///   diff verifier, and Bridge order handler.
/// - SR16-3: Behavioral checks on ActionAvailabilityEvaluator for adopt_religion (irreligion lock,
///   unknown conversion, valid foreign religion) and upgrade_outpost (affordable Camp vs insufficient
///   Influence vs City status).
/// - SR16-4: Line caps, pure LF, zero UTF-8 BOM, lexical brace balance, and strict purity.
/// </summary>
public static class SR16EarlyProgressTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR16-1: Militarist, Expansionist, and Investor diagnostics marshal onto Sandbox sync thread without dropping fallback quotes", () =>
        {
            string access = ReadRepo("src/HumankindLLMBridge/SandboxAccess.cs");
            int milStart = access.IndexOf("TryGetMilitaristRaiseMilitiaDiagnostics(", StringComparison.Ordinal);
            int ownStart = access.IndexOf("internal static bool OwnExploredTerritory(", StringComparison.Ordinal);
            int expStart = access.IndexOf("TryGetExpansionistAnnexDiagnostics(", StringComparison.Ordinal);
            int readRefStart = access.IndexOf("internal static List<object> ReadReferenceCollection(", StringComparison.Ordinal);
            Assert(milStart >= 0 && ownStart > milStart && expStart > ownStart && readRefStart > expStart,
                "Could not locate Militarist/Expansionist diagnostic methods in SandboxAccess.cs.");

            string milBody = access.Substring(milStart, ownStart - milStart);
            string expBody = access.Substring(expStart, readRefStart - expStart);
            foreach (var (name, body) in new[] { ("Militarist", milBody), ("Expansionist", expBody) })
            {
                Assert(body.Contains("SnapshotSyncHook.IsOffSyncFallbackCaptureActive ? Read()", StringComparison.Ordinal) &&
                       body.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() => Read(), out bool ran) && ran", StringComparison.Ordinal),
                    $"{name} diagnostics must marshal onto Sandbox sync thread via lambda while preserving off-sync fallback reads.");
            }

            string socDiag = ReadRepo("src/HumankindLLMBridge/SandboxOrderDiagnostics.SocietyAndProgression.cs");
            int invStart = socDiag.IndexOf("private static void ReadDepositInvestmentSocProg(", StringComparison.Ordinal);
            int narStart = socDiag.IndexOf("private static void ReadNarrativeChoiceSocProg(", StringComparison.Ordinal);
            Assert(invStart >= 0 && narStart > invStart,
                "Could not locate ReadDepositInvestmentSocProg in SandboxOrderDiagnostics.SocietyAndProgression.cs.");
            string invBody = socDiag.Substring(invStart, narStart - invStart);
            Assert(Regex.Matches(invBody, @"SnapshotSyncHook\.IsOffSyncFallbackCaptureActive").Count == 2 &&
                   Regex.Matches(invBody, @"SnapshotSyncHook\.TryExecuteOnSandboxSyncThread\(").Count == 2 &&
                   invBody.Contains("MiInvestorGlobalFailuresSocProg.Invoke(dept, globalArgs)", StringComparison.Ordinal) &&
                   invBody.Contains("MiInvestorPerDepositSocProg.Invoke(dept, depositArgs)", StringComparison.Ordinal),
                "ReadDepositInvestmentSocProg must marshal both MiInvestor calls with non-dropping off-sync fallback.");
        });

        run("SR16-2: adopt_religion and upgrade_outpost stay wired end-to-end with paired action_views", () =>
        {
            string socExt = ReadRepo("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs");
            Assert(socExt.Contains("me.CanChangeStateReligionPerReligion", StringComparison.Ordinal) &&
                   socExt.Contains("CanConvertTo =", StringComparison.Ordinal) &&
                   socExt.Contains("ConversionKnown =", StringComparison.Ordinal),
                "Religion extractor missing CanChangeStateReligionPerReligion / CanConvertTo / ConversionKnown wiring.");

            string mapExt = ReadRepo("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs");
            Assert(mapExt.Contains("EvolveCityAction = MapSettlementAction(\"EvolveToCity\", s.EvolveCityActionInfos)", StringComparison.Ordinal),
                "Settlement extractor missing EvolveCityAction mapping.");

            string translator = ReadRepo("src/HumankindArena.Orchestrator/Tools/Simulation/Translators/EconomyAndSocietyTranslator.cs");
            Assert(translator.Contains("case \"adopt_religion\":", StringComparison.Ordinal) &&
                   translator.Contains("bridgeAction = \"change_state_religion\";", StringComparison.Ordinal) &&
                   translator.Contains("case \"upgrade_outpost\":", StringComparison.Ordinal) &&
                   translator.Contains("bridgeAction = \"evolve_outpost_to_city\";", StringComparison.Ordinal),
                "EconomyAndSocietyTranslator missing adopt_religion or upgrade_outpost translation.");

            string handler = ReadRepo("src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs");
            Assert(handler.Contains("\"adopt_religion\"", StringComparison.Ordinal) &&
                   handler.Contains("\"upgrade_outpost\"", StringComparison.Ordinal) &&
                   handler.Contains("\"change_state_religion\"", StringComparison.Ordinal) &&
                   handler.Contains("\"evolve_outpost_to_city\"", StringComparison.Ordinal) &&
                   handler.Contains("RecordActionView(ctx.Turn, ctx.EmpireIndex, lower, cmd.ActionType, \"pre_action\"", StringComparison.Ordinal) &&
                   handler.Contains("RecordActionView(ctx.Turn, ctx.EmpireIndex, lower, cmd.ActionType, avStage", StringComparison.Ordinal),
                "SimulationOrderToolHandler missing adopt_religion/upgrade_outpost routing, IsNextFrameOrder, or paired action_views.");

            string progOrders = ReadRepo("src/HumankindLLMBridge/Orders/ProgressionAndEventsOrders.cs");
            Assert(progOrders.Contains("case \"change_state_religion\":", StringComparison.Ordinal) &&
                   progOrders.Contains("new OrderChangeReligion { ReligionIndex = relIdx }", StringComparison.Ordinal) &&
                   progOrders.Contains("IsKnownReligionSocProg(empireIndex,relIdx)", StringComparison.Ordinal),
                "Bridge ProgressionAndEventsOrders missing OrderChangeReligion or viewer-scope guard.");

            string settOrders = ReadRepo("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs");
            Assert(settOrders.Contains("case \"evolve_outpost_to_city\":", StringComparison.Ordinal) &&
                   settOrders.Contains("new OrderSettlementEvolveToCity", StringComparison.Ordinal),
                "Bridge SettlementAndEconomyOrders missing OrderSettlementEvolveToCity.");

            string diploDiff = ReadRepo("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SocietyAndDiplomacyDiffVerifier.Diplomacy.cs");
            string settDiff = ReadRepo("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SettlementDiffVerifier.cs");
            Assert(diploDiff.Contains("case \"change_state_religion\":", StringComparison.Ordinal) &&
                   settDiff.Contains("case \"evolve_outpost_to_city\":", StringComparison.Ordinal),
                "Diff verifiers missing change_state_religion or evolve_outpost_to_city branches.");
        });

        run("SR16-3: ActionAvailabilityEvaluator gates adopt_religion and upgrade_outpost accurately", () =>
        {
            var relView = BaseView();
            relView.Religion.StateReligionIndex = 0;
            relView.Religion.IsAtheist = false;
            relView.Religion.IsSecular = false;
            relView.Religion.KnownReligions.Add(new ReligionSummaryDto
            {
                ReligionIndex = 1,
                ConversionKnown = false,
                CanConvertTo = true
            });
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("adopt_religion", relView).IsAvailable,
                "adopt_religion must stay closed when ConversionKnown=false on Bridge >= 0.6.20.");

            relView.Religion.KnownReligions[0].ConversionKnown = true;
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("adopt_religion", relView).IsAvailable,
                "adopt_religion should open when a unique foreign religion has ConversionKnown=true and CanConvertTo=true.");

            relView.Religion.IsSecular = true;
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("adopt_religion", relView).IsAvailable,
                "adopt_religion must close under Secularism irreligion lock.");

            var campView = BaseView();
            campView.Economy.InfluenceStock = 200f;
            campView.Economy.InfluenceStockExact = 200m;
            var camp = new SettlementCompleteState
            {
                SettlementGuid = 888UL,
                Status = "Camp",
                EvolveCityAction = new SettlementActionDto
                {
                    ActionName = "EvolveToCity",
                    IsAvailable = true,
                    Cost = 160f,
                    CostExact = 160m,
                    CurrencyType = "Influence"
                }
            };
            campView.Settlements.Add(camp);
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("upgrade_outpost", campView).IsAvailable,
                "upgrade_outpost should open for an affordable Camp.");

            campView.Economy.InfluenceStock = 100f;
            campView.Economy.InfluenceStockExact = 100m;
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("upgrade_outpost", campView).IsAvailable,
                "upgrade_outpost must close when InfluenceStockExact < CostExact.");

            campView.Economy.InfluenceStock = 200f;
            campView.Economy.InfluenceStockExact = 200m;
            camp.Status = "City";
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("upgrade_outpost", campView).IsAvailable,
                "upgrade_outpost must close for Status=City.");
        });

        run("SR16-4: Line caps, pure LF, zero UTF-8 BOM, lexical brace balance, and strict purity", () =>
        {
            var checks = new (string Rel, int MaxLines, bool RequireLf)[]
            {
                ("src/HumankindLLMBridge/SandboxAccess.cs", 900, true),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.SocietyAndProgression.cs", 600, true),
                ("src/HumankindArena.Orchestrator/Tests/SR16EarlyProgressTests.cs", 1000, true)
            };
            string[] banned =
            {
                "?" + "? 0",
                "?" + "? int.MaxValue",
                "GetValueOrDefault" + "()",
                "sk-" + "st-"
            };
            var negOneAssign = new Regex(@"(?<![=!<>])=" + @"\s*-1\b");
            var emptyCatch = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}");
            string root = FindRepoRoot();

            foreach (var (rel, maxLines, requireLf) in checks)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string text = File.ReadAllText(full);
                if (requireLf)
                    Assert(!text.Contains("\r", StringComparison.Ordinal), $"{rel} must use pure LF.");
                int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines, exceeding cap {maxLines}.");
                Assert(CheckBraceBalance(text) == 0, $"{rel} has unbalanced braces.");
                if (rel.EndsWith("SR16EarlyProgressTests.cs", StringComparison.Ordinal))
                {
                    foreach (string token in banned)
                        Assert(!text.Contains(token, StringComparison.Ordinal), $"{rel} contains banned token {token}.");
                    Assert(!negOneAssign.IsMatch(text), $"{rel} contains banned -1 assignment.");
                    Assert(!emptyCatch.IsMatch(text), $"{rel} contains empty catch block.");
                }
            }
        });
    }

    private static EmpireCompleteHumanView BaseView() => new EmpireCompleteHumanView
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0,
            NumberOfMajorEmpires = 4,
            Turn = 40,
            SandboxFrame = 12,
            WorldWidth = 8,
            WorldHeight = 8,
            BridgeVersion = "0.6.20"
        },
        EraAndCulture = new EraAndCultureState
        {
            CurrentEraIndex = 2
        },
        Economy = new EconomyAndResourcesState(),
        Religion = new ReligionCompleteState()
    };

    private static string ReadRepo(string relPath) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));

    private static int CheckBraceBalance(string s)
    {
        int depth = 0, i = 0, n = s.Length;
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
            throw new InvalidOperationException("SR16EarlyProgress assertion failed: " + message);
    }
}
