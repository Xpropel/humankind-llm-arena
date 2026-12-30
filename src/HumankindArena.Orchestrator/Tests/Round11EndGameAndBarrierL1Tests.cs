using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class Round11EndGameAndBarrierL1Tests
{
    private const string FirstpassDllPath = @".local\HUMANKIND\Humankind_Data\Managed\Amplitude.Mercury.Firstpass.dll";
    private const string FrameworkDllPath = @".local\HUMANKIND\Humankind_Data\Managed\Amplitude.Framework.dll";

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(Round11EndGameAndBarrierL1Tests).Assembly.Location) ?? string.Empty
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string StripCSharpComments(string src)
    {
        var sb = new StringBuilder(src.Length);
        bool inLine = false, inBlock = false, inString = false, inVerbatim = false, inChar = false;
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            char next = i + 1 < src.Length ? src[i + 1] : '\0';
            if (inLine)
            {
                if (c == '\n') { inLine = false; sb.Append(c); }
                continue;
            }
            if (inBlock)
            {
                if (c == '*' && next == '/') { inBlock = false; i++; }
                else if (c == '\n') sb.Append(c);
                continue;
            }
            if (inVerbatim)
            {
                sb.Append(c);
                if (c == '"' && next == '"') { sb.Append(next); i++; }
                else if (c == '"') inVerbatim = false;
                continue;
            }
            if (inString)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < src.Length) { sb.Append(next); i++; }
                else if (c == '"') inString = false;
                continue;
            }
            if (inChar)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < src.Length) { sb.Append(next); i++; }
                else if (c == '\'') inChar = false;
                continue;
            }
            if (c == '/' && next == '/') { inLine = true; i++; continue; }
            if (c == '/' && next == '*') { inBlock = true; i++; continue; }
            if (c == '@' && next == '"') { inVerbatim = true; sb.Append(c); sb.Append(next); i++; continue; }
            if (c == '"') { inString = true; sb.Append(c); continue; }
            if (c == '\'') { inChar = true; sb.Append(c); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static string ReadCode(string root, string rel) =>
        StripCSharpComments(File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar))));

    private static Dictionary<string, (HashSet<string> Fields, HashSet<string> Methods)> ReadPeTypeMembers(
        string dllPath, params string[] fullNames)
    {
        var targets = new HashSet<string>(fullNames, StringComparer.Ordinal);
        var result = new Dictionary<string, (HashSet<string>, HashSet<string>)>(StringComparer.Ordinal);
        using var stream = File.OpenRead(dllPath);
        using var pe = new PEReader(stream);
        MetadataReader reader = pe.GetMetadataReader();
        foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
        {
            TypeDefinition td = reader.GetTypeDefinition(handle);
            string ns = reader.GetString(td.Namespace);
            string name = reader.GetString(td.Name);
            string full = string.IsNullOrEmpty(ns) ? name : ns + "." + name;
            if (!targets.Contains(full)) continue;

            var fields = new HashSet<string>(StringComparer.Ordinal);
            foreach (FieldDefinitionHandle fh in td.GetFields())
                fields.Add(reader.GetString(reader.GetFieldDefinition(fh).Name));

            var methods = new HashSet<string>(StringComparer.Ordinal);
            foreach (MethodDefinitionHandle mh in td.GetMethods())
                methods.Add(reader.GetString(reader.GetMethodDefinition(mh).Name));

            result[full] = (fields, methods);
        }
        return result;
    }

    public static void RunAll(Action<string, Action> Run, Action<bool, string> Assert)
    {
        Run("R11B-1: EndGameFacts, FinalScoreboard, and StateExtractorCore.ResolveLiveGlobalEndGameStatus read synchronous L1 EndGameController + FameRankingController primary with guarded UI fallback", () =>
        {
            string root = FindRepoRoot();
            string endGame = ReadCode(root, "src/HumankindLLMBridge/Extractors/EndGameFacts.cs");
            string scoreboard = ReadCode(root, "src/HumankindLLMBridge/Extractors/FinalScoreboard.cs");
            string stateCore = ReadCode(root, "src/HumankindLLMBridge/Extractors/StateExtractorCore.cs");

            // 1) EndGameFacts: controller L1 read precedes UI fallback for every status/rule scalar and trigger.
            int egCtrlRead = endGame.IndexOf("var controller = SandboxLegalityAccess.TryGetEndGameControllerFacts();", StringComparison.Ordinal);
            int egUiRead = endGame.IndexOf("var ui = UISnapshots.EndGameSnapshot?.PresentationData;", StringComparison.Ordinal);
            int egStatusL1 = endGame.IndexOf("if (controller.Available && controller.Status.HasValue)", StringComparison.Ordinal);
            int egStatusUi = endGame.IndexOf("string uiStatus = ui.EndGameStatus.ToString();", StringComparison.Ordinal);
            int egDefL1 = endGame.IndexOf("if (controller.Available && !string.IsNullOrEmpty(controller.DefinitionName))", StringComparison.Ordinal);
            int egDefUi = endGame.IndexOf("var definitionName = ui.EndGameConditionDefinitionName;", StringComparison.Ordinal);
            int egTurnL1 = endGame.IndexOf("end.TurnLimit = controller.TurnLimit;", StringComparison.Ordinal);
            int egTurnUi = endGame.IndexOf("end.TurnLimit = ui.TurnLimit;", StringComparison.Ordinal);
            int egTrigL1 = endGame.IndexOf("triggeredType = controller.TriggeredType;", StringComparison.Ordinal);
            int egTrigUi = endGame.IndexOf("triggeredType = ui.EndGameConditionType;", StringComparison.Ordinal);

            Assert(egCtrlRead > 0 && egUiRead > egCtrlRead &&
                   egStatusL1 > 0 && egStatusUi > egStatusL1 &&
                   egDefL1 > 0 && egDefUi > egDefL1 &&
                   egTurnL1 > 0 && egTurnUi > egTurnL1 &&
                   egTrigL1 > 0 && egTrigUi > egTrigL1,
                "EndGameFacts.cs must read L1 controller primary before UI EndGameSnapshot fallback for Status, DefinitionName, TurnLimit, and TriggeredType.");

            Assert(endGame.Contains("end.IsInPostEndGame = controller.Available && controller.IsInPostEndGame.HasValue", StringComparison.Ordinal) &&
                   endGame.Contains("end.BlockContinueGame = controller.Available && controller.BlockContinueGame.HasValue", StringComparison.Ordinal) &&
                   endGame.Contains("BridgeViewerSafetyRules.CanExposeFinalRankings(end.EndGameStatus)", StringComparison.Ordinal) &&
                   endGame.Contains("ShouldSuppressDisabledTurnLimit(end.Conditions)", StringComparison.Ordinal) &&
                   endGame.Contains("if (rule.DefinitionData == null || rule.Hidden) continue;", StringComparison.Ordinal) &&
                   endGame.Contains("IsMetKnown = false,", StringComparison.Ordinal) &&
                   endGame.Contains("IsMet = null", StringComparison.Ordinal) &&
                   endGame.Contains("string.Equals(uiDefName, controller.DefinitionName, StringComparison.Ordinal)", StringComparison.Ordinal) &&
                   !endGame.Contains("CheckEndConditions", StringComparison.Ordinal) &&
                   !endGame.Contains("triggeredEndGameCondition", StringComparison.Ordinal),
                "EndGameFacts.cs must preserve L1-primary booleans, CanExposeFinalRankings, hidden-condition filtering, UI definition cross-check, and zero engine trigger calls.");

            // 2) FinalScoreboard: L1 primary before UI fallback, refusing PostEndGame, non-EndGame, contradictory UI definition, or incomplete scope.
            int sbGate = scoreboard.IndexOf("controller.Status != EndGameStatus.EndGame", StringComparison.Ordinal);
            int sbContradict = scoreboard.IndexOf("!string.Equals(uiDefinition, controller.DefinitionName, StringComparison.Ordinal)", StringComparison.Ordinal);
            int sbL1 = scoreboard.IndexOf("EndGameL1Scoreboard.TryReadFinalScoreboard(seats.Value, controller, out FinalScoreboardDto l1Board)", StringComparison.Ordinal);
            int sbUiFallback = scoreboard.IndexOf("ui.RankedEmpireIndexes?.Length != seats", StringComparison.Ordinal);
            int sbScope = scoreboard.IndexOf("ScoreboardScope.Complete(board.EndGameStatus, board, seats)", StringComparison.Ordinal);

            Assert(sbGate > 0 && sbContradict > sbGate && sbL1 > sbContradict &&
                   sbUiFallback > sbL1 && sbScope > sbUiFallback &&
                   scoreboard.Contains("controller.IsInPostEndGame == true", StringComparison.Ordinal),
                "FinalScoreboard.cs must gate on controller EndGame & !PostEndGame, refuse contradictory ui.DefinitionName, read L1 scoreboard primary, and fall back to UI with ScoreboardScope.Complete.");

            // 3) StateExtractorCore.ResolveLiveGlobalEndGameStatus: L1 controller primary before UI fallback.
            int resStart = stateCore.IndexOf("private static string ResolveLiveGlobalEndGameStatus(", StringComparison.Ordinal);
            int resEnd = stateCore.IndexOf("private static bool IsEmpireKnownTo(", StringComparison.Ordinal);
            Assert(resStart > 0 && resEnd > resStart, "Expected ResolveLiveGlobalEndGameStatus boundaries in StateExtractorCore.cs.");
            string resBody = stateCore.Substring(resStart, resEnd - resStart);
            int resL1 = resBody.IndexOf("SandboxLegalityAccess.TryGetEndGameControllerFacts()", StringComparison.Ordinal);
            int resUi = resBody.IndexOf("UISnapshots.EndGameSnapshot?.PresentationData", StringComparison.Ordinal);
            Assert(resL1 > 0 && resUi > resL1 &&
                   resBody.Contains("controller.Available && controller.Status.HasValue", StringComparison.Ordinal) &&
                   !resBody.Contains("SandboxState_GameOver", StringComparison.Ordinal),
                "StateExtractorCore.ResolveLiveGlobalEndGameStatus must read synchronous L1 EndGameController primary before UI fallback without fabricating from sandbox state.");
        });

        Run("R11B-2: BUG 2.3 — StateExtractorCore.ExtractOverview and LlmTurnBarrierController.GetStatus read IsReady/IsLockedByMandatories/IsInBattle from L1 TryGetSimMajorEmpire primary", () =>
        {
            string root = FindRepoRoot();
            string l1Helper = ReadCode(root, "src/HumankindLLMBridge/Extractors/EndGameL1Scoreboard.cs");
            string stateCore = ReadCode(root, "src/HumankindLLMBridge/Extractors/StateExtractorCore.cs");
            string barrier = ReadCode(root, "src/HumankindLLMBridge/LlmTurnBarrierController.cs");

            // 1) Pure L1 helper checks Empire.Index == empireIndex before and after reading IsReady/IsLockedByMandatories/IsInBattle.
            Assert(!l1Helper.Contains("UISnapshots", StringComparison.Ordinal) &&
                   !l1Helper.Contains("PresentationData", StringComparison.Ordinal) &&
                   !l1Helper.Contains("EndGameSnapshot", StringComparison.Ordinal) &&
                   !l1Helper.Contains("GameSnapshot", StringComparison.Ordinal),
                "EndGameL1Scoreboard.cs must be pure synchronous L1 with zero UI snapshot reads.");

            foreach (string token in new[]
                     {
                         "SandboxAccess.TryGetSimMajorEmpire(i)",
                         "SandboxAccess.TryGetSimMajorEmpire(empireIndex)",
                         "AccessTools.Field(TEmpire, \"Index\")",
                         "AccessTools.Property(TEmpire, \"IsReady\")",
                         "AccessTools.Property(TEmpire, \"IsLockedByMandatories\")",
                         "AccessTools.Property(TEmpire, \"IsInBattle\")",
                         "AccessTools.Field(TMajorEmpire, \"FameScore\")",
                         "AccessTools.Method(TFameRankingController, \"FillCurrentEmpireRankings\", new[] { typeof(int[]) })",
                         "AccessTools.Field(TFameRankingController, \"FameRankingFrame\")",
                         "AccessTools.Field(TFameRankingController, \"currentFameRanking\")",
                         "ScoreboardScope.Complete(candidate.EndGameStatus, candidate, seats)",
                         "beforeIdx != empireIndex",
                         "afterIdx != empireIndex"
                     })
            {
                Assert(l1Helper.Contains(token, StringComparison.Ordinal),
                    $"EndGameL1Scoreboard.cs missing required L1 binding or guard `{token}`.");
            }

            // 2) StateExtractorCore.ExtractOverview reads L1 flags before uiInfo fallback.
            int ovStart = stateCore.IndexOf("public static GameOverviewDto ExtractOverview()", StringComparison.Ordinal);
            int ovEnd = stateCore.IndexOf("public static SpectatorGodViewDto BuildGodView(", StringComparison.Ordinal);
            Assert(ovStart > 0 && ovEnd > ovStart, "Expected ExtractOverview boundaries in StateExtractorCore.cs.");
            string ovBody = stateCore.Substring(ovStart, ovEnd - ovStart);
            int ovL1 = ovBody.IndexOf("EndGameL1Scoreboard.TryReadEmpireTurnFlags(idx, out var l1Flags)", StringComparison.Ordinal);
            int ovUi = ovBody.IndexOf("TryGetEmpireInfo(uiGameData, idx)", StringComparison.Ordinal);
            Assert(ovL1 > 0 && ovUi > ovL1 &&
                   ovBody.Contains("IsReady = (hasL1Flags ? l1Flags.IsReady : null) ?? uiInfo?.IsReady", StringComparison.Ordinal) &&
                   ovBody.Contains("IsLockedByMandatories = (hasL1Flags ? l1Flags.IsLockedByMandatories : null) ?? uiInfo?.IsLockedByMandatories", StringComparison.Ordinal) &&
                   ovBody.Contains("IsInBattle = (hasL1Flags ? l1Flags.IsInBattle : null) ?? uiInfo?.IsInBattle", StringComparison.Ordinal),
                "StateExtractorCore.ExtractOverview must read IsReady/IsLockedByMandatories/IsInBattle from L1 primary with guarded uiInfo fallback.");

            // 3) LlmTurnBarrierController.GetStatus reads L1 flags primary and touches UI GameSnapshot lazily only when missing.
            int bsStart = barrier.IndexOf("public static TurnBarrierStatusDto GetStatus()", StringComparison.Ordinal);
            int bsEnd = barrier.IndexOf("[HarmonyPatch(typeof(AIPlayer)", StringComparison.Ordinal);
            Assert(bsStart > 0 && bsEnd > bsStart, "Expected GetStatus boundaries in LlmTurnBarrierController.cs.");
            string bsBody = barrier.Substring(bsStart, bsEnd - bsStart);
            int bsL1 = bsBody.IndexOf("EndGameL1Scoreboard.TryReadEmpireTurnFlags(idx, out var l1Flags)", StringComparison.Ordinal);
            int bsFallbackGuard = bsBody.IndexOf("if (!isEngineReady.HasValue || !isLockedByMandatories.HasValue)", StringComparison.Ordinal);
            int bsUi = bsBody.IndexOf("UISnapshots.GameSnapshot?.PresentationData", StringComparison.Ordinal);
            Assert(bsL1 > 0 && bsFallbackGuard > bsL1 && bsUi > bsFallbackGuard &&
                   bsBody.Contains("IsEngineReady = isEngineReady,", StringComparison.Ordinal) &&
                   bsBody.Contains("IsLockedByMandatories = isLockedByMandatories,", StringComparison.Ordinal),
                "LlmTurnBarrierController.GetStatus must read synchronous L1 flags primary and lazily fall back to UI PresentationData only when L1 flags are unavailable.");
        });

        Run("R11B-3: Zero early-outcome leak before EndGameStatus == EndGame, ScoreboardScope.Complete enforcement, and real 0/false vs null preservation", () =>
        {
            // 1) CanExposeFinalRankings strictly admits only EndGame.
            Assert(BridgeViewerSafetyRules.CanExposeFinalRankings("EndGame") &&
                   BridgeViewerSafetyRules.CanExposeFinalRankings("endgame"),
                "Status EndGame must permit authoritative final rankings.");
            foreach (string? early in new string?[] { "NotEnded", "LastTurn", "PostEndGame", "Unknown", "", null })
            {
                Assert(!BridgeViewerSafetyRules.CanExposeFinalRankings(early),
                    $"Early/non-EndGame status `{early ?? "<null>"}` must never expose final rankings.");
            }

            // 2) ScoreboardScope.Complete enforces exact EndGame phase, bijective seat permutation, real 0m, and non-null fame.
            FinalScoreboardDto MakeBoard(string status = "EndGame") => new()
            {
                EndGameStatus = status,
                DefinitionName = "EndGameDefinition_TurnLimit",
                TriggeredConditionType = "TurnLimit",
                RankedEmpireIndexes = new[] { 2, 1, 0 },
                FinalFamePerEmpireIndex = new decimal?[] { 0m, 420.5m, 420.5m }
            };

            Assert(ScoreboardScope.Complete("EndGame", MakeBoard(), 3),
                "Complete 3-seat EndGame board with tied fame and real 0m must pass ScoreboardScope.Complete.");
            Assert(!ScoreboardScope.Complete("LastTurn", MakeBoard("LastTurn"), 3) &&
                   !ScoreboardScope.Complete("NotEnded", MakeBoard("NotEnded"), 3) &&
                   !ScoreboardScope.Complete("EndGame", MakeBoard("LastTurn"), 3) &&
                   !ScoreboardScope.Complete("EndGame", MakeBoard(), 0) &&
                   !ScoreboardScope.Complete("EndGame", MakeBoard(), null),
                "ScoreboardScope.Complete must reject premature phases, mismatched board phase, and invalid seat counts.");

            foreach (int[] badOrder in new[] { new[] { 1, 0 }, new[] { 1, 0, 0 }, new[] { 2, 1, -1 }, new[] { 2, 1, 3 } })
            {
                var b = MakeBoard();
                b.RankedEmpireIndexes = badOrder;
                Assert(!ScoreboardScope.Complete("EndGame", b, 3),
                    "ScoreboardScope.Complete must reject non-bijective or out-of-range RankedEmpireIndexes.");
            }

            var nullFame = MakeBoard();
            nullFame.FinalFamePerEmpireIndex[0] = null;
            Assert(!ScoreboardScope.Complete("EndGame", nullFame, 3),
                "ScoreboardScope.Complete must reject null fame (must never coerce missing fame to 0m).");

            // 3) NativeMatchOutcome.Read honors L1-equivalent EndGame board order & real 0m and refuses premature phases.
            GameOverviewDto MakeOverview(string status) => new()
            {
                GameId = "r11-endgame",
                LoadId = "r11-load",
                Turn = 150,
                SandboxFrame = 900,
                IsInGame = true,
                EndGameStatus = status,
                NumberOfMajorEmpires = 3,
                MajorEmpires = new List<EmpireSummaryDto>
                {
                    new() { EmpireIndex = 0, IsAlive = true, IsReady = false, IsLockedByMandatories = false, IsInBattle = false },
                    new() { EmpireIndex = 1, IsAlive = true, IsReady = true, IsLockedByMandatories = false, IsInBattle = true },
                    new() { EmpireIndex = 2, IsAlive = true, IsReady = null, IsLockedByMandatories = null, IsInBattle = null }
                },
                FinalScoreboard = MakeBoard("EndGame")
            };

            Assert(NativeMatchOutcome.Read(MakeOverview("NotEnded")) == null &&
                   NativeMatchOutcome.Read(MakeOverview("LastTurn")) == null,
                "NativeMatchOutcome.Read must refuse early outcomes before EndGameStatus == EndGame.");

            var finalOverview = MakeOverview("EndGame");
            var outcome = NativeMatchOutcome.Read(finalOverview);
            Assert(outcome != null && outcome.FirstPlaceEmpireIndex == 2 &&
                   outcome.Standings.Select(s => s.EmpireIndex).SequenceEqual(new[] { 2, 1, 0 }) &&
                   outcome.Standings[0].FinalFame == 420.5m && outcome.Standings[2].FinalFame == 0m,
                "NativeMatchOutcome.Read must preserve tie-broken L1 rank order and real 0m final fame.");

            // 4) Real false vs null remains distinct on overview & turn-barrier empire DTOs.
            Assert(finalOverview.MajorEmpires[0].IsReady == false &&
                   finalOverview.MajorEmpires[0].IsLockedByMandatories == false &&
                   finalOverview.MajorEmpires[0].IsInBattle == false &&
                   finalOverview.MajorEmpires[2].IsReady == null &&
                   finalOverview.MajorEmpires[2].IsLockedByMandatories == null &&
                   finalOverview.MajorEmpires[2].IsInBattle == null,
                "EmpireSummaryDto must distinguish real false from null (unknown).");

            var barrierEmpFalse = new TurnBarrierEmpireStateDto { EmpireIndex = 0, IsEngineReady = false, IsLockedByMandatories = false };
            var barrierEmpNull = new TurnBarrierEmpireStateDto { EmpireIndex = 1, IsEngineReady = null, IsLockedByMandatories = null };
            Assert(barrierEmpFalse.IsEngineReady == false && barrierEmpFalse.IsLockedByMandatories == false &&
                   barrierEmpNull.IsEngineReady == null && barrierEmpNull.IsLockedByMandatories == null,
                "TurnBarrierEmpireStateDto must distinguish real false from null (unknown).");
        });

        Run("R11B-4: PE metadata parity verifies every L1 EndGame, FameRankingController, MajorEmpire.FameScore, and Empire flag symbol in game DLLs", () =>
        {
            if (File.Exists(FirstpassDllPath))
            {
                var meta = ReadPeTypeMembers(
                    FirstpassDllPath,
                    "Amplitude.Mercury.Sandbox.Sandbox",
                    "Amplitude.Mercury.Simulation.EndGameController",
                    "Amplitude.Mercury.Simulation.FameRankingController",
                    "Amplitude.Mercury.Simulation.Empire",
                    "Amplitude.Mercury.Simulation.MajorEmpire",
                    "Amplitude.Mercury.Interop.EndGameSnapshot");

                Assert(meta.TryGetValue("Amplitude.Mercury.Sandbox.Sandbox", out var sb) &&
                       sb.Fields.Contains("EndGameController") &&
                       sb.Fields.Contains("FameRankingController") &&
                       sb.Fields.Contains("NumberOfMajorEmpires") &&
                       sb.Fields.Contains("MajorEmpires"),
                    "Sandbox static EndGame/FameRanking/MajorEmpires fields missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(meta.TryGetValue("Amplitude.Mercury.Simulation.EndGameController", out var egc) &&
                       egc.Fields.Contains("EndGameStatus") &&
                       egc.Fields.Contains("EndGameConditionType") &&
                       egc.Fields.Contains("EndGameDefinition") &&
                       egc.Fields.Contains("EndGameConditionActivation") &&
                       egc.Fields.Contains("TurnLimit") &&
                       egc.Fields.Contains("BlockContinueGame") &&
                       egc.Fields.Contains("IsInPostEndGame") &&
                       egc.Fields.Contains("endGameConditions"),
                    "EndGameController fields missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(meta.TryGetValue("Amplitude.Mercury.Simulation.FameRankingController", out var frc) &&
                       frc.Fields.Contains("FameRankingFrame") &&
                       frc.Fields.Contains("FameRankingInfosPerEmpireIndex") &&
                       frc.Fields.Contains("currentFameRanking") &&
                       frc.Methods.Contains("FillCurrentEmpireRankings"),
                    "FameRankingController fields/FillCurrentEmpireRankings missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(meta.TryGetValue("Amplitude.Mercury.Simulation.Empire", out var emp) &&
                       emp.Fields.Contains("Index") &&
                       emp.Methods.Contains("get_IsReady") &&
                       emp.Methods.Contains("get_IsLockedByMandatories") &&
                       emp.Methods.Contains("get_IsInBattle"),
                    "Empire.Index / IsReady / IsLockedByMandatories / IsInBattle missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(meta.TryGetValue("Amplitude.Mercury.Simulation.MajorEmpire", out var major) &&
                       major.Fields.Contains("FameScore"),
                    "MajorEmpire.FameScore missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(meta.TryGetValue("Amplitude.Mercury.Interop.EndGameSnapshot", out var egs) &&
                       egs.Methods.Contains("Synchronize"),
                    "EndGameSnapshot.Synchronize missing in Amplitude.Mercury.Firstpass.dll.");
            }

            if (File.Exists(FrameworkDllPath))
            {
                var fw = ReadPeTypeMembers(FrameworkDllPath, "Amplitude.Framework.Simulation.EditableProperty");
                Assert(fw.TryGetValue("Amplitude.Framework.Simulation.EditableProperty", out var ep) &&
                       ep.Methods.Contains("get_Value"),
                    "EditableProperty.get_Value missing in Amplitude.Framework.dll.");
            }
        });

        Run("R11B-5: C# 7.3 / net472 hygiene, zero forbidden symbols, and strict line caps <= 970 across all Round 11 Track B files", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int MaxLines, bool RequireCSharp73, bool StrictNoLocalToken)[] owned =
            {
                ("src/HumankindLLMBridge/Extractors/EndGameL1Scoreboard.cs", 970, true, true),
                ("src/HumankindLLMBridge/Extractors/EndGameFacts.cs", 970, true, true),
                ("src/HumankindLLMBridge/Extractors/FinalScoreboard.cs", 970, true, true),
                ("src/HumankindLLMBridge/Extractors/StateExtractorCore.cs", 970, true, false),
                ("src/HumankindLLMBridge/LlmTurnBarrierController.cs", 970, true, true),
                ("src/HumankindArena.Orchestrator/Tests/Round11EndGameAndBarrierL1Tests.cs", 970, false, false)
            };

            string forbiddenLocal = "Local" + "Empire";
            string[] forbiddenBridgeTokens =
            {
                "EffectMapper",
                "DefinitionInspector",
                "DefinitionEffectCache",
                "inspect_definition",
                "AllSettlementsWindowSnapshot",
                "CuriositySnapshot",
                "DistrictCursorSnapshot",
                "ArmyCursorSnapshot",
                "SettlementCursorSnapshot",
                "DiplomaticSnapshot",
                "CivilizationSnapshot"
            };

            var fileScopedNs = new Regex(@"^\s*namespace\s+[^\r\n;{]+;", RegexOptions.Multiline | RegexOptions.Compiled);
            var targetTypedNew = new Regex(@"(?<![A-Za-z0-9_\.])new\s*\(\s*\)", RegexOptions.Compiled);

            foreach (var (rel, maxLines, requireCSharp73, strictNoLocal) in owned)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Owned Round 11 Track B file missing: {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= maxLines && lines <= 970,
                    $"{rel} has {lines} lines (cap <= {maxLines} and <= 970).");

                string raw = File.ReadAllText(full);
                string code = StripCSharpComments(raw);

                if (requireCSharp73)
                {
                    Assert(!fileScopedNs.IsMatch(code) &&
                           !code.Contains("using var ", StringComparison.Ordinal) &&
                           !code.Contains("??=", StringComparison.Ordinal) &&
                           !code.Contains("is not null", StringComparison.Ordinal) &&
                           !targetTypedNew.IsMatch(code),
                        $"{rel} contains C# 8+ syntax incompatible with net472 / C# 7.3.");

                    foreach (string bad in forbiddenBridgeTokens)
                    {
                        Assert(!code.Contains(bad, StringComparison.Ordinal),
                            $"{rel} must never reference forbidden token `{bad}`.");
                    }

                    if (strictNoLocal)
                    {
                        Assert(!raw.Contains(forbiddenLocal, StringComparison.OrdinalIgnoreCase),
                            $"{rel} must never reference desktop-seat LocalEmpire token.");
                    }
                    else
                    {
                        // StateExtractorCore.cs exposes GameOverviewDto.LocalEmpireIndex = SpectatorController.LocalSeat();
                        // verify zero simulation/snapshot LocalEmpire reads exist.
                        Assert(!code.Contains("." + forbiddenLocal, StringComparison.Ordinal) &&
                               !code.Contains("get_" + forbiddenLocal, StringComparison.Ordinal) &&
                               !code.Contains("\"" + forbiddenLocal + "\"", StringComparison.Ordinal),
                            $"{rel} must never read desktop-seat LocalEmpire from simulation or snapshots.");
                    }
                }
            }
        });
    }
}
