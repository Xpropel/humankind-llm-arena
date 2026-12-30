using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-26 tactical patch verification suite:
/// - SR26-MT-1: FormatNuclearReadiness emits exact single-unit air_command(op="nuclear_strike", ...)
///   when CanLaunch=true, CanStrikeTarget=true, and coords match WorldWidth; handles multi-unit notes
///   and WillDeclareWar=null diplomacy notice.
/// - SR26-MT-2: War-required (WillDeclareWar=true), blocked target (TargetOutOfRange / Diplomatic flags),
///   no-target-tile, no-ready-unit, coordinate mismatch, and TargetExists=false fail-closed cases.
/// - SR26-MT-3: Pure LF, zero BOM, line caps, zero secrets, and zero python artifacts check.
/// </summary>
public static class SR26MilTacticalPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR26-MT-1: Nuclear readiness preview emits executable single-unit nuclear_strike call when ready", () =>
        {
            var view = MakeView(empire: 1, turn: 358, width: 100, height: 50);
            int tile = 31 * 100 + 22;

            var readyResp = MakeResponse(tile, col: 22, row: 31, targetExists: true, targetFlags: "None",
                canStrike: true, willDeclareWar: false,
                new NuclearReadinessUnitDto { UnitGuid = 42457UL, CanLaunch = true, FailureFlags = "None" },
                new NuclearReadinessUnitDto { UnitGuid = 42458UL, CanLaunch = true, FailureFlags = "None" },
                new NuclearReadinessUnitDto { UnitGuid = 42459UL, CanLaunch = false, FailureFlags = "SelectionDontHaveAbility" });

            string rendered = NativeCombatPreviewPanels.Format(view, readyResp);
            Assert(rendered.Contains("### Launch Step", StringComparison.Ordinal) &&
                   rendered.Contains("Executable launch call: `air_command(op=\"nuclear_strike\", squadronId=\"42456\", units=\"42457\", x=22, y=31)`", StringComparison.Ordinal) &&
                   rendered.Contains("exactly one `unitId` per launch; other ready unitIds: 42458", StringComparison.Ordinal) &&
                   !rendered.Contains("units=\"42457,42458\"", StringComparison.Ordinal) &&
                   !rendered.Contains("WillDeclareWar` is `unknown`", StringComparison.Ordinal) &&
                   !rendered.Contains("does NOT auto-declare war", StringComparison.Ordinal),
                $"Expected exact single-unit launch call for ready nuclear preview:\n{rendered}");

            readyResp.NuclearReadiness!.WillDeclareWar = null;
            string unknownWar = NativeCombatPreviewPanels.Format(view, readyResp);
            Assert(unknownWar.Contains("Executable launch call: `air_command(op=\"nuclear_strike\", squadronId=\"42456\", units=\"42457\", x=22, y=31)`", StringComparison.Ordinal) &&
                   unknownWar.Contains("`WillDeclareWar` is `unknown`", StringComparison.Ordinal),
                $"Expected diplomacy caution when WillDeclareWar is null:\n{unknownWar}");
        });

        run("SR26-MT-2: Nuclear readiness preview handles war-required, blocked, missing-target, mismatch, and unready cases safely", () =>
        {
            var view = MakeView(empire: 1, turn: 358, width: 100, height: 50);
            int tile = 31 * 100 + 22;

            var warFirst = MakeResponse(tile, col: 22, row: 31, targetExists: true,
                targetFlags: "DiplomaticAbilityCannotNuclearStrike", canStrike: false, willDeclareWar: true,
                new NuclearReadinessUnitDto { UnitGuid = 42457UL, CanLaunch = true, FailureFlags = "None" });
            string warRendered = NativeCombatPreviewPanels.Format(view, warFirst);
            Assert(warRendered.Contains("Blocked until war is declared first (`WillDeclareWar=true`)", StringComparison.Ordinal) &&
                   warRendered.Contains("Call template after declaring war: `air_command(op=\"nuclear_strike\", squadronId=\"42456\", units=\"42457\", x=22, y=31)`", StringComparison.Ordinal) &&
                   !warRendered.Contains("Executable launch call:", StringComparison.Ordinal) &&
                   warRendered.Contains("does NOT auto-declare war", StringComparison.Ordinal),
                $"Expected war-first gating without executable pre-war call:\n{warRendered}");

            var blocked = MakeResponse(tile, col: 22, row: 31, targetExists: null,
                targetFlags: "TargetOutOfRange", canStrike: false, willDeclareWar: null,
                new NuclearReadinessUnitDto { UnitGuid = 42457UL, CanLaunch = true, FailureFlags = "None" });
            string blockedRendered = NativeCombatPreviewPanels.Format(view, blocked);
            Assert(blockedRendered.Contains("Blocked on this target tile (`CanStrikeTarget=false`, `TargetFailureFlags=TargetOutOfRange`)", StringComparison.Ordinal) &&
                   !blockedRendered.Contains("Executable launch call:", StringComparison.Ordinal) &&
                   !blockedRendered.Contains("air_command(op=\"nuclear_strike\"", StringComparison.Ordinal),
                $"Blocked target must not emit executable nuclear launch call:\n{blockedRendered}");

            var badCoords = MakeResponse(tile, col: 99, row: 1, targetExists: true,
                targetFlags: "None", canStrike: true, willDeclareWar: false,
                new NuclearReadinessUnitDto { UnitGuid = 42457UL, CanLaunch = true, FailureFlags = "None" });
            string badCoordsRendered = NativeCombatPreviewPanels.Format(view, badCoords);
            Assert(!badCoordsRendered.Contains("Executable launch call:", StringComparison.Ordinal) &&
                   !badCoordsRendered.Contains("x=99", StringComparison.Ordinal) &&
                   badCoordsRendered.Contains("Target readiness is incomplete", StringComparison.Ordinal),
                $"Mismatched coordinates must fail closed:\n{badCoordsRendered}");

            var noTargetExists = MakeResponse(tile, col: 22, row: 31, targetExists: false,
                targetFlags: "None", canStrike: true, willDeclareWar: false,
                new NuclearReadinessUnitDto { UnitGuid = 42457UL, CanLaunch = true, FailureFlags = "None" });
            string noExistsRendered = NativeCombatPreviewPanels.Format(view, noTargetExists);
            Assert(!noExistsRendered.Contains("Executable launch call:", StringComparison.Ordinal) &&
                   noExistsRendered.Contains("Target readiness is incomplete", StringComparison.Ordinal),
                $"TargetExists=false must not emit executable launch call:\n{noExistsRendered}");

            var sqOnly = MakeResponse(tile: null, col: null, row: null, targetExists: null,
                targetFlags: null, canStrike: null, willDeclareWar: null,
                new NuclearReadinessUnitDto { UnitGuid = 42457UL, CanLaunch = true, FailureFlags = "None" });
            string sqOnlyRendered = NativeCombatPreviewPanels.Format(view, sqOnly);
            Assert(sqOnlyRendered.Contains("targetId=\"nuclear:42456:<x>,<y>\"", StringComparison.Ordinal) &&
                   sqOnlyRendered.Contains("air_command(op=\"nuclear_strike\", squadronId=\"42456\", units=\"42457\", x=<x>, y=<y>)", StringComparison.Ordinal) &&
                   !sqOnlyRendered.Contains("Nuclear Capability & Silo Guidance", StringComparison.Ordinal),
                $"Squadron-only ready preview must guide to target preview without missing-ability guidance:\n{sqOnlyRendered}");

            var unready = MakeResponse(tile, col: 22, row: 31, targetExists: true,
                targetFlags: "None", canStrike: true, willDeclareWar: false,
                new NuclearReadinessUnitDto { UnitGuid = 42459UL, CanLaunch = false, FailureFlags = "SquadronLockedByBattle" });
            string unreadyRendered = NativeCombatPreviewPanels.Format(view, unready);
            Assert(unreadyRendered.Contains("No unit in this preview reports `CanLaunch=true`", StringComparison.Ordinal) &&
                   !unreadyRendered.Contains("Executable launch call:", StringComparison.Ordinal),
                $"Unready units must not emit executable launch call:\n{unreadyRendered}");
        });

        run("SR26-MT-3: Patch file hygiene (pure LF, zero BOM, line caps, zero secrets, zero python files)", () =>
        {
            string root = FindRepoRoot();
            foreach (var (rel, cap) in new[]
                     {
                         ("src/HumankindArena.CliHost/Panels/NativeCombatPreviewPanels.Extended.cs", 980),
                         ("src/HumankindArena.Orchestrator/Tests/SR26MilTacticalPatchTests.cs", 250)
                     })
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(bytes.Length > 0, $"Empty file: {rel}");
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"UTF-8 BOM in {rel}");
                string text = Encoding.UTF8.GetString(bytes);
                Assert(!text.Contains('\r'), $"CR byte found in LF file {rel}");
                Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), $"Secret prefix found in {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (cap {cap}).");
            }

            string[] pyHits = Directory.GetFiles(root, "*.*", SearchOption.AllDirectories)
                .Where(p => p.EndsWith(".py", StringComparison.OrdinalIgnoreCase) ||
                            p.EndsWith(".pyc", StringComparison.OrdinalIgnoreCase) ||
                            p.EndsWith(".pyo", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            Assert(pyHits.Length == 0, $"Forbidden Python artifacts present: {string.Join(", ", pyHits.Take(5))}");
        });
    }

    private static EmpireCompleteHumanView MakeView(int empire, int turn, int width, int height) => new()
    {
        Meta = new TurnMetaAndVictoryState { EmpireIndex = empire, Turn = turn, SandboxFrame = 950, WorldWidth = width, WorldHeight = height },
        Military = new MilitaryCompleteState()
    };

    private static NativeCombatQueryResponse MakeResponse(
        int? tile, int? col, int? row, bool? targetExists, string? targetFlags, bool? canStrike, bool? willDeclareWar,
        params NuclearReadinessUnitDto[] units) => new()
    {
        Selection = new NativeCombatQueryRequest
        {
            Viewer = 1, Turn = 358, Kind = CombatPreviewChecks.NuclearReadinessKind,
            SquadronGuid = 42456UL, TileIndex = tile
        },
        SandboxFrame = 950,
        Succeeded = true,
        RequestStatus = "Ok",
        NuclearReadiness = new NuclearReadinessPreviewDto
        {
            SquadronGuid = 42456UL,
            Units = units.ToList(),
            TargetTileIndex = tile,
            TargetColumn = col,
            TargetRow = row,
            TargetExists = targetExists,
            TargetFailureFlags = targetFlags,
            CanStrikeTarget = canStrike,
            WillDeclareWar = willDeclareWar
        }
    };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "docs")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
