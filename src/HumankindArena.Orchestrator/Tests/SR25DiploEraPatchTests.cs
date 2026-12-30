using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-25 Diplomacy feedback closure suite (diplo-era-eng):
    /// - SR25-DiploEra-1 (SR24-B FB#1): Explain CrisisStatus=OnGoing clearing rules (linking observed
    ///   bilateral Demand# labels without leaking IncomingReference or inventing IDs/timers) and align
    ///   FormatTradeCrisisRuleLine while honoring TradeNetworkTests/Patrol #107 forbidden substrings.
    /// - SR25-DiploEra-2: Verify line caps, pure LF EOL, zero BOM, zero secrets, and DemandResponses.cs
    ///   untouched at &lt;= 400L.
    /// </summary>
    public static class SR25DiploEraPatchTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR25-DiploEra-1 (SR24-B FB#1): Crisis OnGoing and OnGoingCrisis explain clearing rules without fake timers or forbidden claims", () =>
            {
                // (a) OnGoing crisis with an observed HMAC-bound incoming Demand + Trade OnGoingCrisis lock.
                var v = BuildView(viewer: 2, peer: 1, turn: 247, frame: 800, crisisStatus: "OnGoing");
                var row = new DemandDto
                {
                    Index = 0, InitiatorEmpireIndex = 1, TargetEmpireIndex = 2,
                    GrievanceType = "OppressingTheFaithful", Status = "Valid",
                    TargetGainType = "Territory", TargetTerritoryIndex = 14, GrievanceCount = 1, TurnCreated = 245
                };
                Assert(DemandIdentity.Bind(v.Meta, row, 0, "sr25-test-secret"), "DemandIdentity.Bind failed.");
                v.Diplomacy.Demands = new List<DemandDto> { row };
                v.Diplomacy.MajorRelations[0].ExternalTrade = new TradePartnerStateDto
                {
                    RoadStatus = "Active", TradeFailureFlags = "OnGoingCrisis", IsLuxuryTradeAllowed = true,
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new()
                        {
                            ResourceType = "Resource12", ResourceName = "Luxury12", AvailableCount = 2, PurchasedCount = 1,
                            IncreaseTradeFailures = "OnGoingCrisis", DecreaseTradeFailures = "OnGoingCrisis"
                        }
                    }
                };
                string panel = EnginePanelInspector.InspectPanel(v, "diplomacy", "1");
                Assert(panel.Contains($"Crisis OnGoing", StringComparison.Ordinal) &&
                       panel.Contains($"Clearing [rows: Demand#{DemandIdentity.Label(row)}]: AcceptDemands clears to None when no claims remain", StringComparison.Ordinal) &&
                       panel.Contains("WithdrawDemands clears to None only if no peer claim remains", StringComparison.Ordinal) &&
                       panel.Contains("RefuseDemands->DemandRefused (may keep lock)", StringComparison.Ordinal) &&
                       panel.Contains("not a fixed timer", StringComparison.Ordinal) &&
                       !panel.Contains(row.IncomingReference, StringComparison.Ordinal) &&
                       panel.Contains("Trade Crisis Lock (`OnGoingCrisis`)", StringComparison.Ordinal) &&
                       panel.Contains("Check CrisisStatus and bilateral demands (clears when the native crisis returns to None, not on a fixed timer).", StringComparison.Ordinal) &&
                       !panel.Contains("continue delivering", StringComparison.Ordinal) &&
                       !panel.Contains("charging", StringComparison.Ordinal) &&
                       !panel.Contains("pending Demand", StringComparison.Ordinal),
                    "OnGoing crisis / trade lock panel mismatch:\n" + panel);

                // (b) OnGoing crisis with empty Demands omits [rows: ...] (never invents a Demand ID).
                var noRows = BuildView(viewer: 2, peer: 1, turn: 247, frame: 810, crisisStatus: "OnGoing");
                string noRowsPanel = EnginePanelInspector.InspectPanel(noRows, "diplomacy", "1");
                Assert(noRowsPanel.Contains("Clearing: AcceptDemands clears to None when no claims remain", StringComparison.Ordinal) &&
                       !noRowsPanel.Contains("[rows:", StringComparison.Ordinal),
                    "OnGoing crisis with empty Demands must omit [rows: ...]:\n" + noRowsPanel);

                // (c) Non-OnGoing statuses (None / DemandRefused) must not emit OnGoing clearing clause.
                var noneView = BuildView(viewer: 2, peer: 1, turn: 247, frame: 820, crisisStatus: "None");
                string nonePanel = EnginePanelInspector.InspectPanel(noneView, "diplomacy", "1");
                Assert(!nonePanel.Contains("Clearing:", StringComparison.Ordinal) &&
                       !nonePanel.Contains("Clearing [rows:", StringComparison.Ordinal),
                    "CrisisStatus=None must not emit OnGoing clearing clause:\n" + nonePanel);
                var refusedView = BuildView(viewer: 2, peer: 1, turn: 247, frame: 821, crisisStatus: "DemandRefused");
                refusedView.Diplomacy.MajorRelations[0].Conflict!.LastRefuserEmpireIndex = 2;
                string refusedPanel = EnginePanelInspector.InspectPanel(refusedView, "diplomacy", "1");
                Assert(refusedPanel.Contains("Crisis DemandRefused", StringComparison.Ordinal) &&
                       !refusedPanel.Contains("Clearing:", StringComparison.Ordinal) &&
                       !refusedPanel.Contains("Clearing [rows:", StringComparison.Ordinal),
                    "CrisisStatus=DemandRefused must not emit OnGoing clearing clause:\n" + refusedPanel);

                // (d) Direct FormatTradeCrisisRuleLine check honors existing invariants & zero forbidden phrases.
                string tradeLine = EnginePanelInspector.FormatTradeCrisisRuleLine(1, v.Diplomacy.MajorRelations[0].ExternalTrade);
                Assert(tradeLine.Contains("Trade Crisis Lock (`OnGoingCrisis`)", StringComparison.Ordinal) &&
                       tradeLine.Contains("The link reports a crisis lock", StringComparison.Ordinal) &&
                       tradeLine.Contains("Read delivery and link upkeep separately.", StringComparison.Ordinal) &&
                       tradeLine.Contains("clears when the native crisis returns to None, not on a fixed timer", StringComparison.Ordinal) &&
                       !tradeLine.Contains("pending Demand", StringComparison.Ordinal),
                    "FormatTradeCrisisRuleLine mismatch: " + tradeLine);
            });

            run("SR25-DiploEra-2: Line caps, exact LF EOL, zero BOM, zero secrets, and zero Python files", () =>
            {
                string root = FindRepoRoot();
                var checks = new[]
                {
                    ("src/HumankindArena.CliHost/Panels/WarAndVassalPanels.cs", 970),
                    ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Minor.cs", 975),
                    ("src/HumankindArena.CliHost/Panels/DemandResponses.cs", 400),
                    ("src/HumankindArena.Orchestrator/Tests/SR25DiploEraPatchTests.cs", 200)
                };
                string secretPrefix = "sk-" + "st-";
                foreach (var (relPath, maxLines) in checks)
                {
                    string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                    byte[] raw = File.ReadAllBytes(full);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                        $"{relPath} must have 0 BOM.");
                    string text = Utf8NoBom.GetString(raw);
                    Assert(!text.Contains('\r'), $"{relPath} must use pure LF EOL.");
                    Assert(!text.Contains(secretPrefix, StringComparison.Ordinal), $"{relPath} contains forbidden secret prefix.");
                    int lines = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
                    Assert(lines <= maxLines, $"{relPath} has {lines} lines (cap {maxLines}).");
                }
                Assert(Directory.EnumerateFiles(root, "*.py", SearchOption.AllDirectories)
                    .All(p => p.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal)),
                    "Zero *.py files permitted in repo.");
            });
        }

        private static EmpireCompleteHumanView BuildView(int viewer, int peer, int turn, int frame, string crisisStatus) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", GameId = "sr25-g", LoadId = "sr25-l", EmpireIndex = viewer,
                Turn = turn, SandboxFrame = frame, NumberOfMajorEmpires = 4, IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = viewer, IsSelf = true, IsAlive = true },
                    new() { EmpireIndex = peer, IsAlive = true }
                }
            },
            Economy = new EconomyAndResourcesState { MoneyStock = 1000f, MoneyStockExact = 1000m, InfluenceStock = 500f, InfluenceStockExact = 500m },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = viewer,
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = peer, OtherEmpireName = $"Peer{peer}", IsFullyKnown = true, OtherIsAlive = true,
                        IsAtWar = false, DiplomaticState = "Peace",
                        Conflict = new EmbassyConflictDto
                        {
                            ViewerEmpireIndex = viewer, PartnerEmpireIndex = peer,
                            CrisisStatus = crisisStatus, DemandSourcesRead = true
                        },
                        PendingTreatyPropositions = new List<PendingTreatyPropositionDto>(),
                        AvailableActions = new List<DiplomaticActionOptionDto>()
                    }
                }
            }
        };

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
