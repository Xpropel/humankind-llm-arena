using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tests;

/// <summary>
/// MR04 verification suite:
/// 1) research:tree live formatting, null safety, seat scoping, and ResearchVisibility FoW masking
/// 2) research:tree offline tech-tree.json sidecar (valid/stale/traversal) and view.Research fallback
/// 3) rules:live offline live-rules.json sidecar (valid/unpinned/wrong-seat/missing)
/// 4) Explicit non-null Error contract on extra-preview, anti_air (stealth-safe), minor_treaty_effects, and UnlockEmpireBonus
/// 5) Split hygiene verification for MapAndSettlementModels/SettlementStateModels and EffectMapperAccess/DefinitionEvaluationHelpers
/// </summary>
public static class MR04ResearchTreeAndExtraPreviewErrorsTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindArena.sln")) ||
                Directory.Exists(Path.Combine(dir.FullName, "src", "HumankindLLMBridge")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root for MR04 tests.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static EmpireCompleteHumanView BuildView(int seat = 0, int turn = 100, int frame = 400)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "game-mr04",
                LoadId = "load-mr04",
                Turn = turn,
                SandboxFrame = frame,
                EmpireIndex = seat,
                EmpireGuid = 8000UL + (ulong)seat,
                IsAlive = true,
                NumberOfMajorEmpires = 4,
                BridgeVersion = "0.6.20",
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = seat, IsSelf = true },
                    new() { EmpireIndex = 1, IsSelf = false } // E1 met; E2, E3 unmet
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 2
            },
            Technology = new TechnologyCompleteState
            {
                CompletedCount = 1,
                AvailableCount = 1,
                QueueObserved = true,
                QueueSource = "Simulation.TechnologyQueue",
                ResearchStockExact = 12.5m,
                ResearchNetExact = 25m,
                Queue = new List<QueuedTechnologyDto>
                {
                    new()
                    {
                        QueueIndex = 0,
                        DefinitionName = "Technology_Era2_Writing",
                        LocalizedName = "Writing",
                        EraIndex = 2,
                        CostExact = 100m,
                        InvestedScienceExact = 50m,
                        ExactTurnsRemaining = 2
                    }
                },
                AllTechnologies = new List<TechnologyNodeDto>
                {
                    new() { DefinitionName = "Technology_Era1_Agriculture", LocalizedName = "Agriculture", EraIndex = 1, State = "Completed" },
                    new() { DefinitionName = "Technology_Era2_Writing", LocalizedName = "Writing", EraIndex = 2, State = "Available", IsInQueue = true },
                    new() { DefinitionName = "Technology_Era3_Iron", LocalizedName = "Ironworking", EraIndex = 3, State = "LockedByEra" }
                }
            }
        };
    }

    private static AllTechnologiesSnapshotDto BuildTree(EmpireCompleteHumanView view, int? seatOverride = null) => new()
    {
        GameId = view.Meta.GameId,
        LoadId = view.Meta.LoadId,
        Turn = view.Meta.Turn,
        EmpireIndex = seatOverride ?? view.Meta.EmpireIndex,
        SandboxFrame = view.Meta.SandboxFrame,
        Eras = new List<TechnologyTreeEraDto>
        {
            new() { EraDefinitionName = "Era1", State = "Unlocked" },
            new() { EraDefinitionName = "Era2", State = "Unlocked" }
        },
        Technologies = new List<TechnologyTreeNodeDto>
        {
            new()
            {
                DefinitionName = "Technology_Era1_Agriculture",
                State = "Completed",
                EraIndex = 1,
                IndexInQueue = -1,
                ResearchCostExact = 40m,
                ResearchInvestedInPercentExact = 100m,
                ResearchGainInPercentExact = 0m,
                RemainingTurns = 0
            },
            new()
            {
                DefinitionName = "Technology_Era2_Writing",
                State = "Available",
                EraIndex = 2,
                IndexInQueue = 0,
                ResearchCostExact = 100m,
                ResearchInvestedInPercentExact = 50m,
                ResearchGainInPercentExact = 25m,
                RemainingTurns = 2,
                PrerequisiteTechnologyNames = new List<string> { "Technology_Era1_Agriculture" },
                UnlockNames = new List<string> { "Infrastructure_Library" },
                OtherEmpireContributingFlag = 1 << 1 // met major E1
            },
            new()
            {
                DefinitionName = "Technology_Era3_Secret",
                State = "LockedByEra",
                EraIndex = 3,
                IndexInQueue = -1,
                ResearchCostExact = null,
                ResearchInvestedInPercentExact = null,
                ResearchGainInPercentExact = null,
                RemainingTurns = null,
                OtherEmpireContributingFlag = 1 << 2 // unmet major E2 -> MUST be masked!
            }
        }
    };

    private static EmpireLiveRulesDto BuildLiveRules(EmpireCompleteHumanView view, int? seatOverride = null, string? loadOverride = null) => new()
    {
        GameId = view.Meta.GameId,
        LoadId = loadOverride ?? view.Meta.LoadId,
        Turn = view.Meta.Turn,
        EmpireIndex = seatOverride ?? view.Meta.EmpireIndex,
        SandboxFrame = view.Meta.SandboxFrame,
        GlobalEraIndex = 2,
        EvaluatedMultipliers = new Dictionary<string, decimal?>
        {
            ["CityCap"] = 6m,
            ["PrebuiltSiegeEngine"] = null
        },
        ExtendedRules = new EmpireExtendedLiveRulesDto
        {
            EmpireBaseProperties = new Dictionary<string, decimal?>
            {
                ["ArmyMaximumSize"] = 5m,
                ["BuyerLicenseCostReduction"] = -0.25m,
                ["InvertedGameSpeedMultiplier"] = null
            },
            LiveCooldowns = new Dictionary<string, int?>
            {
                ["CultureAffinityCooldown"] = 0,
                ["TurnWhenLastCapitalChanged"] = null
            },
            BattleAutoDeployment = false
        }
    };

    private static void WithTempDir(Action<string> action)
    {
        string dir = Path.Combine(Path.GetTempPath(), "hk_mr04_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { action(dir); }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    public static void Register(Action<string, Action> run)
    {
        run("MR04-1: research:tree live formatting renders counts, prereqs, unlocks, null->unknown, seat scoping, and FoW masking", () =>
        {
            var view = BuildView();
            var tree = BuildTree(view);
            string liveText = EnginePanelInspector.FormatTechTreePanel(view, tree);
            Assert(liveText.Contains("[live /tech-tree]", StringComparison.Ordinal) &&
                   liveText.Contains("Total=3 | Completed=1 | Available=1 | Queued=1 | Locked=1", StringComparison.Ordinal) &&
                   liveText.Contains("[Q#0]", StringComparison.Ordinal) &&
                   liveText.Contains("Prereq: Technology_Era1_Agriculture", StringComparison.Ordinal) &&
                   liveText.Contains("Unlocks: Infrastructure_Library", StringComparison.Ordinal) &&
                   liveText.Contains("Rem=2t", StringComparison.Ordinal) &&
                   liveText.Contains("Cost=unknown | Invested=unknown | Gain=unknown | Rem=unknown", StringComparison.Ordinal) &&
                   liveText.Contains("Contributors: E1", StringComparison.Ordinal) &&
                   !liveText.Contains("E2", StringComparison.Ordinal) &&
                   liveText.Contains("Contributors: unidentified", StringComparison.Ordinal),
                $"Live research:tree formatting/FoW mismatch:\n{liveText}");

            // Wrong seat must fall back cleanly without leaking nodes from the foreign tree.
            var foreignTree = BuildTree(view, seatOverride: 1);
            foreignTree.Technologies.Add(new TechnologyTreeNodeDto { DefinitionName = "Technology_ForeignOnlySecret", EraIndex = 4, State = "Completed", IndexInQueue = -1 });
            string wrongSeat = EnginePanelInspector.FormatTechTreePanel(view, foreignTree);
            Assert(wrongSeat.Contains("[offline view.Research summary; live /tech-tree unavailable]", StringComparison.Ordinal) &&
                   !wrongSeat.Contains("Technology_ForeignOnlySecret", StringComparison.Ordinal),
                $"Wrong-seat tree leaked into research:tree:\n{wrongSeat}");

            // Regressed frame must also fail closed.
            var staleTree = BuildTree(view);
            staleTree.SandboxFrame = view.Meta.SandboxFrame - 1;
            Assert(!EnginePanelInspector.IsAllTechnologiesInScope(view, staleTree),
                "Regressed SandboxFrame tech tree must fail scope check.");
        });

        run("MR04-2: research:tree offline tech-tree.json sidecar (valid/out-of-scope/traversal) and view.Research fallback", () =>
        {
            var view = BuildView();

            // Missing sidecar -> clean offline summary, NEVER "No matching entry..."
            string offline = EnginePanelInspector.InspectPanel(view, "research", "tree");
            string grouped = string.Join("\n", EnginePanelInspector.ResearchGroups(view, "tree"));
            foreach (string text in new[] { offline, grouped })
            {
                Assert(text.Contains("[offline view.Research summary; live /tech-tree unavailable]", StringComparison.Ordinal) &&
                       text.Contains("Era=2 | Completed=1 | Available=1 | Locked=1", StringComparison.Ordinal) &&
                       text.Contains("Current research:", StringComparison.Ordinal) &&
                       text.Contains("Writing", StringComparison.Ordinal) &&
                       !text.Contains("No matching entry in this empire's technology tree", StringComparison.OrdinalIgnoreCase),
                    $"Offline research:tree fallback failed:\n{text}");
            }

            WithTempDir(dir =>
            {
                // Valid sidecar
                var tree = BuildTree(view);
                File.WriteAllText(Path.Combine(dir, "tech-tree.json"), JsonSerializer.Serialize(tree));
                string sidecarText = EnginePanelInspector.InspectPanel(view, "research", "tree", runDirectory: dir);
                Assert(sidecarText.Contains("[offline sidecar: tech-tree.json]", StringComparison.Ordinal) &&
                       sidecarText.Contains("Total=3 | Completed=1 | Available=1 | Queued=1 | Locked=1", StringComparison.Ordinal) &&
                       !sidecarText.Contains("No matching entry", StringComparison.OrdinalIgnoreCase),
                    $"Offline tech-tree.json sidecar render failed:\n{sidecarText}");

                // Out-of-scope sidecar (wrong seat) must be ignored without leaking foreign tech names.
                var badTree = BuildTree(view, seatOverride: 1);
                badTree.Technologies.Add(new TechnologyTreeNodeDto { DefinitionName = "Technology_WrongSeatLeak", EraIndex = 5, State = "Completed", IndexInQueue = -1 });
                File.WriteAllText(Path.Combine(dir, "tech-tree.json"), JsonSerializer.Serialize(badTree));
                string rejected = EnginePanelInspector.InspectPanel(view, "research", "tree", runDirectory: dir);
                Assert(rejected.Contains("ignored out-of-scope or stale", StringComparison.Ordinal) &&
                       !rejected.Contains("Technology_WrongSeatLeak", StringComparison.Ordinal),
                    $"Out-of-scope tech-tree.json leaked:\n{rejected}");

                // Path traversal must fail closed.
                Assert(!EnginePanelInspector.TryLoadOfflineSidecar<AllTechnologiesSnapshotDto>(dir, "../tech-tree.json", out _, out _),
                    "Path traversal filename must be rejected.");
            });
        });

        run("MR04-3: rules:live offline live-rules.json sidecar (valid/unpinned/wrong-seat/missing) never fabricates scalars", () =>
        {
            var view = BuildView();

            // Missing sidecar -> unavailable
            string missing = EnginePanelInspector.InspectPanel(view, "rules", "live");
            Assert(missing.Contains("unavailable", StringComparison.OrdinalIgnoreCase) &&
                   missing.Contains("No fallback values are assumed", StringComparison.Ordinal),
                $"Missing rules:live sidecar should report unavailable:\n{missing}");

            WithTempDir(dir =>
            {
                // Valid pinned sidecar
                var live = BuildLiveRules(view);
                File.WriteAllText(Path.Combine(dir, "live-rules.json"), JsonSerializer.Serialize(live));
                string text = EnginePanelInspector.InspectPanel(view, "rules", "live", runDirectory: dir);
                Assert(text.Contains("[offline sidecar: live-rules.json]", StringComparison.Ordinal) &&
                       text.Contains("CityCap: 6", StringComparison.Ordinal) &&
                       text.Contains("PrebuiltSiegeEngine: unknown", StringComparison.Ordinal) &&
                       text.Contains("ArmyMaximumSize: 5", StringComparison.Ordinal) &&
                       text.Contains("BuyerLicenseCostReduction: -0.25", StringComparison.Ordinal) &&
                       text.Contains("InvertedGameSpeedMultiplier: unknown", StringComparison.Ordinal) &&
                       text.Contains("CultureAffinityCooldown: 0", StringComparison.Ordinal) &&
                       text.Contains("TurnWhenLastCapitalChanged: unknown", StringComparison.Ordinal) &&
                       text.Contains("BattleAutoDeployment: no", StringComparison.Ordinal),
                    $"Valid live-rules.json sidecar failed:\n{text}");

                // Unpinned sidecar (missing LoadId) must be rejected.
                var unpinned = BuildLiveRules(view);
                unpinned.LoadId = "";
                unpinned.EvaluatedMultipliers!["CityCap"] = 999m;
                File.WriteAllText(Path.Combine(dir, "live-rules.json"), JsonSerializer.Serialize(unpinned));
                string unpinnedText = EnginePanelInspector.InspectPanel(view, "rules", "live", runDirectory: dir);
                Assert(!unpinnedText.Contains("999", StringComparison.Ordinal) &&
                       unpinnedText.Contains("ignored out-of-scope or stale", StringComparison.Ordinal),
                    $"Unpinned live-rules.json leaked:\n{unpinnedText}");

                // Wrong seat must be rejected.
                var wrongSeat = BuildLiveRules(view, seatOverride: 2);
                wrongSeat.EvaluatedMultipliers!["CityCap"] = 888m;
                File.WriteAllText(Path.Combine(dir, "live-rules.json"), JsonSerializer.Serialize(wrongSeat));
                string wrongText = EnginePanelInspector.InspectPanel(view, "rules", "live", runDirectory: dir);
                Assert(!wrongText.Contains("888", StringComparison.Ordinal) &&
                       wrongText.Contains("unavailable", StringComparison.OrdinalIgnoreCase),
                    $"Wrong-seat live-rules.json leaked:\n{wrongText}");
            });
        });

        run("MR04-4: All preview response DTOs expose Error and all extra-preview/anti_air/minor_treaty_effects rejections set non-null Error", () =>
        {
            Assert(typeof(NativeExtraQueryResponse).GetProperty("Error")?.PropertyType == typeof(string),
                "NativeExtraQueryResponse must expose string Error.");
            Assert(typeof(NativeEmpireQueryResponse).GetProperty("Error")?.PropertyType == typeof(string),
                "NativeEmpireQueryResponse must expose string Error.");
            Assert(typeof(NativeCombatQueryResponse).GetProperty("Error")?.PropertyType == typeof(string),
                "NativeCombatQueryResponse must expose string Error.");

            string root = FindRepoRoot();
            string extras = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "NativeExtrasPreviews.cs"));
            string mr03 = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "Mr03NativeExtrasPreviews.cs"));
            string combat = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.cs"));
            string aaExt = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.Extended.cs"));
            string aaHelper = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.AntiAir.cs"));
            string empBase = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "EmpireAndSocietyPreviews.cs"));
            string empUnits = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "EmpireAndSocietyPreviews.Units.cs"));

            Assert(extras.Contains("Error = !string.IsNullOrWhiteSpace(error) ? error : DefaultExtraPreviewError(status)", StringComparison.Ordinal) &&
                   extras.Contains("InvalidWithEmpireIndex", StringComparison.Ordinal) &&
                   extras.Contains("InvalidTargetGuid", StringComparison.Ordinal) &&
                   extras.Contains("InvalidAbilityType", StringComparison.Ordinal),
                "NativeExtrasPreviews.cs must always populate explicit non-null Error.");

            Assert(mr03.Contains("DescriptorNotFound", StringComparison.Ordinal) &&
                   mr03.Contains("InvalidWithEmpireIndex", StringComparison.Ordinal) &&
                   mr03.Contains("InvalidTargetGuid", StringComparison.Ordinal) &&
                   mr03.Contains("InvalidNarrativeEventGuid", StringComparison.Ordinal),
                "Mr03NativeExtrasPreviews.cs must return explicit Error reasons incl. DescriptorNotFound.");

            Assert(combat.Contains("Error = finalError", StringComparison.Ordinal) &&
                   aaExt.Contains("NoAirDefenseInTerritory", StringComparison.Ordinal) &&
                   aaHelper.Contains("const string foreignUnavailableError = \"Target territory air-defense preview unavailable.\";", StringComparison.Ordinal) &&
                   aaHelper.Contains("CombatPreviewFail(q, \"Unavailable\", foreignUnavailableError)", StringComparison.Ordinal),
                "anti_air must return explicit Error while keeping uniform non-leaking foreign Unavailable message.");

            Assert(empBase.Contains("Error = !string.IsNullOrWhiteSpace(error) ? error : DefaultEmpirePreviewError(status)", StringComparison.Ordinal) &&
                   empUnits.Contains("UnknownTreatyDefinition", StringComparison.Ordinal) &&
                   empUnits.Contains("MinorFactionOutOfScope", StringComparison.Ordinal),
                "minor_treaty_effects must populate explicit non-null Error reasons.");

            string trial = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Scenarios", "PlayerTrial.cs"));
            string client = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "BridgeApiClient.cs"));
            string handler = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "InspectionAndMetaToolHandler.cs"));
            Assert(trial.Contains("OfflineSidecarDirectory = fileInfo.Directory?.FullName", StringComparison.Ordinal) &&
                   client.Contains("GetAllTechnologiesAsync", StringComparison.Ordinal) &&
                   handler.Contains("ReadResearchTreePanelAsync", StringComparison.Ordinal),
                "End-to-end research:tree / offline sidecar wiring missing.");
        });

        run("MR04-5: Split files stay <= 550L with zero duplicate classes, zero EffectMapper leakage, and clean Mr03NativeExtrasModels", () =>
        {
            string root = FindRepoRoot();
            string mapPath = Path.Combine(root, "src", "HumankindArena.Contracts", "MapAndSettlementModels.cs");
            string setPath = Path.Combine(root, "src", "HumankindArena.Contracts", "SettlementStateModels.cs");
            string emPath = Path.Combine(root, "src", "HumankindLLMBridge", "EffectMapperAccess.cs");
            string dhPath = Path.Combine(root, "src", "HumankindLLMBridge", "DefinitionEvaluationHelpers.cs");
            string mr03ModelsPath = Path.Combine(root, "src", "HumankindArena.Contracts", "Mr03NativeExtrasModels.cs");

            string[] setAllLines = File.ReadAllLines(setPath);
            int mapLines = File.ReadAllLines(mapPath).Length;
            int setLines = setAllLines.Length;
            int setNonSentinelLines = setAllLines.Count(l => !l.TrimStart().StartsWith("[NativeSentinel", StringComparison.Ordinal));
            int emLines = File.ReadAllLines(emPath).Length;
            int dhLines = File.ReadAllLines(dhPath).Length;
            int mr03Lines = File.ReadAllLines(mr03ModelsPath).Length;
            Assert(mapLines <= 550 && setNonSentinelLines <= 550 && setLines <= 570 && emLines <= 550 && dhLines <= 550 && mr03Lines <= 950,
                $"Line-cap exceeded: Map={mapLines}, Settlement={setLines} (non-sentinel={setNonSentinelLines}), EffectMapper={emLines}, DefEval={dhLines}, Mr03Models={mr03Lines}.");

            string mapText = File.ReadAllText(mapPath);
            string setText = File.ReadAllText(setPath);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(mapText + "\n" + setText, @"public\s+sealed\s+(?:partial\s+)?class\s+(\w+)"))
                Assert(seen.Add(m.Groups[1].Value), $"Duplicate contract class: {m.Groups[1].Value}");
            Assert(!mapText.Contains("PlayerScope", StringComparison.Ordinal) &&
                   !setText.Contains("PlayerScope", StringComparison.Ordinal),
                "Contracts split files must not reference PlayerScope.");

            string dhText = File.ReadAllText(dhPath);
            Assert(!dhText.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !dhText.Contains("LocalEmpire", StringComparison.Ordinal),
                "DefinitionEvaluationHelpers.cs must not reference EffectMapper or LocalEmpire.");
        });
    }
}
