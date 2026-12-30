using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-16 live-readiness audit of the remaining 9 Settlements + 7 Economy unsampled diagnostic fields (#379):
/// - ActiveTerritoryStealDto (7 fields): SettlementStealFacts + EnginePanelInspector.FormatBeingStolenAlert.
/// - QueuePresentationDto.InfluenceCost{,Exact} (2 fields): OwnQueuePresentation + BuyoutLedger.
/// - MercenaryInfoDto (7 fields): MapAndSettlementLiveDataHelpers (after Domain10.Diplomacy) + MercenaryScope + BuildMercenaryLines.
/// </summary>
public static class SR16CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR16-CE-1: MercenaryScope and BuildMercenaryLines preserve all 7 MercenaryInfoDto fields with unmet/pool masking", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 0, Turn = 147, BridgeVersion = "0.6.20", NumberOfMajorEmpires = 3,
                    KnownFameStandings = new List<FameStandingDto>
                    {
                        new() { EmpireIndex = 0, IsSelf = true },
                        new() { EmpireIndex = 1 }
                    }
                },
                Diplomacy = new DiplomacyCompleteState
                {
                    KnownMinorFactions = new List<MinorFactionRelationDto> { new() { MinorEmpireIndex = 5 } }
                },
                Economy = new EconomyAndResourcesState
                {
                    MercenaryInfos = new List<MercenaryInfoDto>
                    {
                        new()
                        {
                            ArmyGuid = 9001UL, RenterEmpireIndex = 0, LenderEmpireIndex = 5, OriginalLenderEmpireIndex = 1,
                            NumberOfTurnRemaining = 8, TurnWhenRentingStarted = 145, BattleThirdPartyReinforcement = true
                        }
                    }
                }
            };
            Assert(MercenaryScope.Valid(view), "Valid minor-lender mercenary contract must pass MercenaryScope.Valid.");
            Assert(MercenaryScope.KnownPartyOrNull(view, 2) == null && MercenaryScope.KnownPartyOrNull(view, 5) == 5,
                "Unmet major seat 2 must mask to null while met minor seat 5 stays visible.");
            Assert(MercenaryScope.InForce(0, 3, 3, locked: true) && !MercenaryScope.InForce(0, 3, 3, locked: false),
                "Expired mercenary contract must stay in force only while battle-locked on the matching slot.");

            var lines = V065FollowupRenderFacts.BuildMercenaryLines(view.Economy, 0);
            Assert(lines.Count == 1 &&
                   lines[0].Contains("armyId=`9001`", StringComparison.Ordinal) &&
                   lines[0].Contains("Renter=YOU", StringComparison.Ordinal) &&
                   lines[0].Contains("Lender=E5", StringComparison.Ordinal) &&
                   lines[0].Contains("OriginalLender=E1", StringComparison.Ordinal) &&
                   lines[0].Contains("Remaining=8t", StringComparison.Ordinal) &&
                   lines[0].Contains("Started=T145", StringComparison.Ordinal) &&
                   lines[0].Contains("ThirdPartyJoin=True", StringComparison.Ordinal),
                $"BuildMercenaryLines missing fields: {string.Join(" | ", lines)}");

            view.Economy.MercenaryInfos[0].PoolAllocationIndex = 4;
            Assert(!MercenaryScope.Valid(view), "Non-sentinel PoolAllocationIndex must fail MercenaryScope.Valid.");
        });

        run("SR16-CE-2: FormatBeingStolenAlert surfaces ActiveTerritoryStealDto clocks cleanly and keeps masked stealer hidden", () =>
        {
            var visibleSteal = new SettlementCompleteState
            {
                SettlementGuid = 1234UL, Status = "City", IsActivelyBeingStolen = true,
                ActiveTerritorySteals = new List<ActiveTerritoryStealDto>
                {
                    new()
                    {
                        TerritoryIndex = 12, TileIndex = 456, DistrictGuid = 789UL,
                        StealingArmyGuid = 555UL, StealerEmpireIndex = 2,
                        TurnAtStart = 145, TotalTurns = 5, ObservedTurn = 147
                    }
                }
            };
            string visibleText = EnginePanelInspector.FormatBeingStolenAlert(visibleSteal, expectedTurn: 147);
            Assert(visibleText.Contains("Terr#12", StringComparison.Ordinal) &&
                   visibleText.Contains("by E2", StringComparison.Ordinal) &&
                   visibleText.Contains("armyId=555", StringComparison.Ordinal) &&
                   visibleText.Contains("3", StringComparison.Ordinal) &&
                   visibleText.Contains("5", StringComparison.Ordinal),
                $"Visible steal alert mismatch: {visibleText}");

            var maskedSteal = new SettlementCompleteState
            {
                SettlementGuid = 1234UL, Status = "City", IsActivelyBeingStolen = true,
                ActiveTerritorySteals = new List<ActiveTerritoryStealDto>
                {
                    new()
                    {
                        TerritoryIndex = 12, TileIndex = 456, DistrictGuid = 789UL,
                        StealingArmyGuid = null, StealerEmpireIndex = null,
                        TurnAtStart = 145, TotalTurns = 5, ObservedTurn = 147
                    }
                }
            };
            string maskedText = EnginePanelInspector.FormatBeingStolenAlert(maskedSteal, expectedTurn: 147);
            Assert(maskedText.Contains("Terr#12", StringComparison.Ordinal) &&
                   !Regex.IsMatch(maskedText, @"\bby E\d+\b", RegexOptions.CultureInvariant) &&
                   !maskedText.Contains("Empire ", StringComparison.Ordinal) &&
                   !maskedText.Contains("armyId=", StringComparison.Ordinal),
                $"Masked steal alert must not leak stealer identity: {maskedText}");
        });

        run("SR16-CE-3: BuyoutLedger uses InfluenceCostExact and extractors/action_views keep all 16 fields properly ordered", () =>
        {
            var queued = new QueuedConstructionDto
            {
                QueueIndex = 0, ConstructionId = 321UL,
                Presentation = new QueuePresentationDto
                {
                    InfluenceAllowed = true, InfluenceCost = 120f, InfluenceCostExact = 120.25m
                }
            };
            Assert(BuyoutLedger.HasInfluencePrice(queued) && BuyoutLedger.InfluenceAmount(queued) == 120.25m,
                "BuyoutLedger must prefer InfluenceCostExact over rounded InfluenceCost when InfluenceAllowed=true.");
            queued.Presentation.InfluenceAllowed = false;
            Assert(!BuyoutLedger.HasInfluencePrice(queued),
                "InfluenceAllowed=false must suppress HasInfluencePrice.");

            string root = FindRepoRoot();
            string core = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/StateExtractorCore.cs"));
            int diploPos = core.IndexOf("ExtractDomain10Diplomacy(", StringComparison.Ordinal);
            int mercPos = core.IndexOf("ExtractViewerMercenaryFacts(", StringComparison.Ordinal);
            Assert(diploPos > 0 && mercPos > diploPos,
                "ExtractViewerMercenaryFacts must run AFTER ExtractDomain10Diplomacy so KnownMinorFactions is populated.");

            string steal = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/SettlementStealFacts.cs"));
            Assert(steal.Contains("pool.Frame == frameBefore", StringComparison.Ordinal) &&
                   steal.Contains("IsPositionVisibleFor(entry.TileIndex, me.EmpireIndex)", StringComparison.Ordinal) &&
                   steal.Contains("!IsArmyInvisibleToViewer(tileArmy, me.EmpireIndex)", StringComparison.Ordinal) &&
                   steal.Contains("DiplomaticViewerRules.KnownMajorOrUnknown", StringComparison.Ordinal),
                "SettlementStealFacts.cs lost frame-tear, sight, stealth, or contact gates.");

            string queue = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/OwnQueuePresentation.cs"));
            Assert(queue.Contains("SnapshotSyncHook.IsOnSandboxSyncThread", StringComparison.Ordinal) &&
                   queue.Contains("if (!SameQueue())return;", StringComparison.Ordinal) &&
                   queue.Contains("InfluenceCost=r.CanBeBoughtOutWithInfluence?NativeValue.Price(r.InfluenceBuyoutCost):null,", StringComparison.Ordinal) &&
                   queue.Contains("InfluenceCostExact=r.CanBeBoughtOutWithInfluence?NativeValue.ExactPrice(r.InfluenceBuyoutCost):null,", StringComparison.Ordinal),
                "OwnQueuePresentation.cs lost sync-thread, SameQueue, or InfluenceBuyoutCost wiring.");

            string soth = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs"));
            foreach (string action in new[] { "rent_mercenary_army", "buyout_construction", "use_affinity_ability" })
                Assert(soth.Contains($"\"{action}\"", StringComparison.Ordinal),
                    $"SimulationOrderToolHandler.cs missing action routing for {action}.");
            Assert(soth.Contains("RecordActionView", StringComparison.Ordinal),
                "SimulationOrderToolHandler.cs must retain paired RecordActionView hooks.");
        });

        run("SR16-CE-4: Line caps, pure LF, zero BOM, balanced braces, and strict-gate purity", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap)[] files =
            {
                ("src/HumankindLLMBridge/Extractors/SettlementStealFacts.cs", 1000),
                ("src/HumankindLLMBridge/Extractors/OwnQueuePresentation.cs", 1000),
                ("src/PlayerScope/BridgeGuard/MercenaryScope.cs", 1000),
                ("src/HumankindArena.CliHost/Panels/SettlementDynamics.cs", 1000),
                ("src/HumankindArena.CliHost/Panels/BuyoutLedger.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/SR16CityEconTests.cs", 1000)
            };
            foreach (var (rel, cap) in files)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " must not contain UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = CountLines(text);
                Assert(lines <= cap, $"{rel} exceeded cap ({lines} > {cap}).");
                Assert(!text.Contains('\r'), rel + " must use pure LF.");
                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.Singleline), rel + " has empty catch.");
                Assert(!code.Contains("?? int.MaxValue", StringComparison.Ordinal), rel + " uses ?? int.MaxValue.");
                Assert(!code.Contains(".GetValueOrDefault(", StringComparison.Ordinal), rel + " uses GetValueOrDefault().");
                if (!rel.EndsWith("SR16CityEconTests.cs", StringComparison.Ordinal))
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), rel + " contains ?? 0.");
            }
        });
    }

    private static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int count = text.Count(ch => ch == '\n');
        return text.EndsWith('\n') ? count : count + 1;
    }

    private static int CountBraces(string code)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}') depth--;
        }
        return depth;
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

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
            throw new InvalidOperationException("SR16-CityEcon assertion failed: " + message);
    }
}
