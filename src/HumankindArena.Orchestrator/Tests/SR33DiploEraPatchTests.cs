using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-33 Diplomacy / Era suite (diplo-era-eng):
    /// - SR33-DiploEra-1 (F17): CultureChoiceTimelineTracker monotonically persists
    ///   NextFactionChoiceDto.FirstObservedPendingTurn across Bridge restarts and save/reload
    ///   (new LoadId on same GameId) without fabricating PendingSinceTurn, ignoring FrameSkew,
    ///   unavailable Domain2.EraAndCulture, IsConfirmed=null, and int.MaxValue sentinels.
    /// - SR33-DiploEra-2 (F17): Resets cleanly on faction change, new GameId, turn rollback,
    ///   confirmation, and cancellation; isolates per RunDirectory; fails closed on corrupt JSON.
    /// - SR33-DiploEra-3: Wiring invariants (BridgeApiClient, ArenaMatchRunner, MetaEraEconomyExtractor),
    ///   line caps, pure LF, zero BOM, zero secrets, and zero *.py files.
    /// </summary>
    public static class SR33DiploEraPatchTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR33-DiploEra-1 (F17): FirstObservedPendingTurn persists monotonically across restart and save/reload", () =>
            {
                string tmp = CreateTempDir();
                try
                {
                    var t1 = new CultureChoiceTimelineTracker(tmp);
                    var v1 = BuildCultureView("g1", "L1", seat: 0, turn: 40, era: 2, chosen: true, confirmed: false,
                        faction: "Era2_Romans", firstObserved: 40);
                    t1.Apply(v1);
                    Assert(v1.EraAndCulture.NextFactionChoice.FirstObservedPendingTurn == 40 &&
                           v1.EraAndCulture.NextFactionChoice.PendingSinceTurn == null &&
                           File.Exists(t1.SidecarPath) &&
                           !Directory.EnumerateFiles(tmp, "*.tmp").Any(),
                        "Initial observation must persist FirstObservedPendingTurn=40 without PendingSinceTurn or leftover .tmp.");

                    // Simulated process/Bridge restart + reload (new LoadId, same GameId) where Bridge reset to 42.
                    var t2 = new CultureChoiceTimelineTracker(tmp);
                    var v2 = BuildCultureView("g1", "L2", seat: 0, turn: 42, era: 2, chosen: true, confirmed: false,
                        faction: "Era2_Romans", firstObserved: 42);
                    t2.Apply(v2);
                    Assert(v2.EraAndCulture.NextFactionChoice.FirstObservedPendingTurn == 40 &&
                           t2.GetFirstObservedPendingTurn(0) == 40,
                        $"Save/reload must preserve floor 40, got {v2.EraAndCulture.NextFactionChoice.FirstObservedPendingTurn}.");

                    // Bridge cold read with FirstObservedPendingTurn=null still restores persisted floor 40.
                    var v3 = BuildCultureView("g1", "L3", seat: 0, turn: 43, era: 2, chosen: true, confirmed: false,
                        faction: "Era2_Romans", firstObserved: null);
                    t2.Apply(v3);
                    Assert(v3.EraAndCulture.NextFactionChoice.FirstObservedPendingTurn == 40,
                        "Null incoming FirstObservedPendingTurn must restore floor 40.");

                    // Unobserved IsConfirmed=null, FrameSkew, unavailable section, and int.MaxValue must not clobber 40.
                    var vNullConf = BuildCultureView("g1", "L3", 0, 44, 2, true, null, "Era2_Romans", null);
                    t2.Apply(vNullConf);
                    Assert(vNullConf.EraAndCulture.NextFactionChoice.FirstObservedPendingTurn == null &&
                           t2.GetFirstObservedPendingTurn(0) == 40,
                        "IsConfirmed=null must not emit stale observation or erase stored floor 40.");

                    var vSkew = BuildCultureView("g1", "L3", 0, 44, 2, false, false, "", null);
                    vSkew.DiagnosticsWarnings.Add("CultureChoice.FrameSkew");
                    t2.Apply(vSkew);
                    Assert(t2.GetFirstObservedPendingTurn(0) == 40, "FrameSkew must not erase stored floor 40.");

                    var vUnavail = BuildCultureView("g1", "L3", 0, 44, 2, false, false, "", null);
                    vUnavail.UnavailableSections.Add("Domain2.EraAndCulture");
                    t2.Apply(vUnavail);
                    Assert(t2.GetFirstObservedPendingTurn(0) == 40, "Unavailable Domain2.EraAndCulture must not erase floor 40.");

                    var vSentinel = BuildCultureView("g1", "L3", 0, int.MaxValue, 2, true, false, "Era2_Romans", null);
                    t2.Apply(vSentinel);
                    Assert(t2.GetFirstObservedPendingTurn(0) == 40, "int.MaxValue sentinel turn must not clobber floor 40.");
                    ArchitectureUnitTests.PreviewTimeline275(t2);
                }
                finally
                {
                    if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
                }
            });

            run("SR33-DiploEra-2 (F17): Tracker resets on change/rollback/confirm/cancel, isolates runs, and fails closed", () =>
            {
                string tmpA = CreateTempDir();
                string tmpB = CreateTempDir();
                try
                {
                    var a = new CultureChoiceTimelineTracker(tmpA);
                    a.Apply(BuildCultureView("g1", "L1", 0, 40, 2, true, false, "Era2_Romans", 40));

                    // Separate RunDirectory never inherits another match's entry even on identical GameId.
                    var b = new CultureChoiceTimelineTracker(tmpB);
                    var vb = BuildCultureView("g1", "L1", 0, 45, 2, true, false, "Era2_Romans", 45);
                    b.Apply(vb);
                    Assert(vb.EraAndCulture.NextFactionChoice.FirstObservedPendingTurn == 45,
                        "Distinct RunDirectory must remain isolated across matches sharing a GameId.");

                    // Changed faction resets floor.
                    var vChanged = BuildCultureView("g1", "L1", 0, 44, 2, true, false, "Era2_Greeks", 44);
                    a.Apply(vChanged);
                    Assert(vChanged.EraAndCulture.NextFactionChoice.FirstObservedPendingTurn == 44,
                        "Changed pending faction must reset FirstObservedPendingTurn.");

                    // Different GameId resets floor.
                    var vNewGame = BuildCultureView("g2", "L9", 0, 46, 2, true, false, "Era2_Greeks", 46);
                    a.Apply(vNewGame);
                    Assert(vNewGame.EraAndCulture.NextFactionChoice.FirstObservedPendingTurn == 46,
                        "New GameId must reset FirstObservedPendingTurn.");

                    // Turn rollback resets floor.
                    var vRollback = BuildCultureView("g2", "L10", 0, 41, 2, true, false, "Era2_Greeks", 41);
                    a.Apply(vRollback);
                    Assert(vRollback.EraAndCulture.NextFactionChoice.FirstObservedPendingTurn == 41,
                        "Turn rollback must reset FirstObservedPendingTurn.");

                    // Positive confirmation clears entry without writing stale FirstObservedPendingTurn.
                    var vConfirmed = BuildCultureView("g2", "L10", 0, 42, 2, true, true, "Era2_Greeks", null);
                    a.Apply(vConfirmed);
                    Assert(vConfirmed.EraAndCulture.NextFactionChoice.FirstObservedPendingTurn == null &&
                           new CultureChoiceTimelineTracker(tmpA).GetFirstObservedPendingTurn(0) == null,
                        "Confirmation must clear persisted sidecar entry.");

                    // Cancellation clears entry cleanly.
                    a.Apply(BuildCultureView("g2", "L10", 0, 50, 3, true, false, "Era3_Franks", 50));
                    a.Apply(BuildCultureView("g2", "L10", 0, 51, 3, false, false, "", null));
                    Assert(new CultureChoiceTimelineTracker(tmpA).GetFirstObservedPendingTurn(0) == null,
                        "Cancellation must clear persisted sidecar entry.");

                    // Corrupt JSON fails closed.
                    File.WriteAllText(Path.Combine(tmpB, CultureChoiceTimelineTracker.SidecarFileName), "{bad-json", Utf8NoBom);
                    bool threwJson = false;
                    try { _ = new CultureChoiceTimelineTracker(tmpB); }
                    catch (InvalidDataException) { threwJson = true; }
                    Assert(threwJson, "Corrupt sidecar JSON must fail closed with InvalidDataException.");

                    // Duplicate seat row fails closed.
                    File.WriteAllText(
                        Path.Combine(tmpB, CultureChoiceTimelineTracker.SidecarFileName),
                        "{\"SchemaVersion\":1,\"Entries\":[{\"GameId\":\"g\",\"Seat\":0,\"Era\":1,\"PendingFaction\":\"A\",\"FirstObservedTurn\":10,\"LastObservedTurn\":10},{\"GameId\":\"g\",\"Seat\":0,\"Era\":1,\"PendingFaction\":\"B\",\"FirstObservedTurn\":11,\"LastObservedTurn\":11}]}",
                        Utf8NoBom);
                    bool threwDup = false;
                    try { _ = new CultureChoiceTimelineTracker(tmpB); }
                    catch (InvalidDataException) { threwDup = true; }
                    Assert(threwDup, "Duplicate seat entry in sidecar must fail closed.");
                }
                finally
                {
                    if (Directory.Exists(tmpA)) Directory.Delete(tmpA, recursive: true);
                    if (Directory.Exists(tmpB)) Directory.Delete(tmpB, recursive: true);
                }
            });

            run("SR33-DiploEra-3: Wiring invariants, line caps, pure LF, zero BOM, zero secrets, and zero Python files", () =>
            {
                string root = FindRepoRoot();
                string bridgeClient = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/BridgeApiClient.cs"), Utf8NoBom);
                string runner = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/ArenaMatchRunner.cs"), Utf8NoBom);
                string metaExt = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs"), Utf8NoBom);
                Assert(bridgeClient.Contains("Volatile.Read(ref _cultureChoiceTimeline)?.Apply(view);", StringComparison.Ordinal) &&
                       runner.Contains("_bridge.AttachCultureChoiceTimeline(new CultureChoiceTimelineTracker(recorder.RunDirectory));", StringComparison.Ordinal) &&
                       runner.Contains("_bridge.AttachCultureChoiceTimeline(null);", StringComparison.Ordinal) &&
                       metaExt.Contains("if (observed >= 0) ec.NextFactionChoice.FirstObservedPendingTurn = observed;", StringComparison.Ordinal),
                    "SR-33 CultureChoiceTimelineTracker wiring or MetaEraEconomyExtractor pin missing.");

                var checks = new[]
                {
                    ("src/HumankindArena.Orchestrator/CultureChoiceTimelineTracker.cs", 250),
                    ("src/HumankindArena.Orchestrator/BridgeApiClient.cs", 900),
                    ("src/HumankindArena.Orchestrator/ArenaMatchRunner.cs", 980),
                    ("src/HumankindArena.Orchestrator/Tests/SR33DiploEraPatchTests.cs", 250)
                };
                string secretPrefix = "sk-" + "st-";
                foreach (var (relPath, maxLines) in checks)
                {
                    byte[] raw = File.ReadAllBytes(Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar)));
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), $"{relPath} must have 0 BOM.");
                    string text = Utf8NoBom.GetString(raw);
                    Assert(!text.Contains(secretPrefix, StringComparison.Ordinal), $"{relPath} contains forbidden secret prefix.");
                    Assert(!text.Contains('\r'), $"{relPath} must be pure LF.");
                    int lf = text.Count(c => c == '\n');
                    Assert(lf <= maxLines, $"{relPath} has {lf} lines (cap {maxLines}).");
                }
                Assert(Directory.EnumerateFiles(root, "*.py", SearchOption.AllDirectories)
                    .All(p => p.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal)),
                    "Zero *.py files permitted in repo.");
            });
        }

        private static EmpireCompleteHumanView BuildCultureView(
            string gameId, string loadId, int seat, int turn, int era,
            bool chosen, bool? confirmed, string faction, int? firstObserved) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                GameId = gameId,
                LoadId = loadId,
                EmpireIndex = seat,
                Turn = turn,
                SandboxFrame = 100 + turn,
                IsAlive = true
            },
            UnavailableSections = new List<string>(),
            DiagnosticsWarnings = new List<string>(),
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = era,
                HasChosenNextFaction = chosen,
                NextFactionName = faction,
                IsNextFactionConfirmed = confirmed,
                NextFactionChoice = new NextFactionChoiceDto
                {
                    IsChosen = chosen,
                    IsConfirmed = confirmed,
                    NextFactionName = faction,
                    FirstObservedPendingTurn = firstObserved
                }
            }
        };

        private static string CreateTempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sr33_diplo_era_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static string FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "docs", "RouteProofMatrix-411.csv"))) return dir;
                dir = Path.GetDirectoryName(dir) ?? string.Empty;
            }
            throw new DirectoryNotFoundException("Could not locate repo root containing docs/RouteProofMatrix-411.csv.");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
