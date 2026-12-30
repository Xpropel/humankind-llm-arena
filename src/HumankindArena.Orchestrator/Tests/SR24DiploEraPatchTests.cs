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
    /// SR-24 Diplomacy &amp; Grievance feedback closure suite (diplo-era-eng):
    /// - SR24-DiploEra-1 (SR23r2-A FB#1): Gate and disclose DemandUnavailable when incoming/outbound
    ///   demand row(s) fail DemandBundle.Review (including unbound Status=Invalid claims), while
    ///   keeping valid HMAC-bound Invalid-only claims (DemandActionDiffVerifier) and legacy empty-Demands
    ///   snapshots intact, and preserving native FailureFlags (e.g. DemandRefused).
    /// - SR24-DiploEra-2 (SR23r2-A FB#4): Clarify ObsoleteGain as an expiry/obsolescence figure distinct
    ///   from active renounce payout without altering the existing ObsoleteGain=`&lt;n&gt;` Money prefix.
    /// - SR24-DiploEra-3: Verify line caps, exact LF EOL, zero BOM, zero secrets, and zero Python files.
    /// </summary>
    public static class SR24DiploEraPatchTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR24-DiploEra-1 (SR23r2-A FB#1): Invalid/unreviewable demands gate response buttons and match DemandUnavailable", () =>
            {
                // (a) Unbound Status=Invalid incoming demand on 0.6.20: DemandBundle.Review is empty -> hide buttons & warn.
                var blocked = BuildPeaceView("0.6.20", viewer: 2, peer: 3, turn: 147, frame: 500);
                blocked.Diplomacy.Demands = new List<DemandDto>
                {
                    new() { Index = 1189560551, InitiatorEmpireIndex = 3, TargetEmpireIndex = 2, GrievanceType = "OppressingTheFaithful",
                        Status = "Invalid", TargetGainType = "Territory", TargetTerritoryIndex = 10, GrievanceCount = 1, TurnCreated = 146 }
                };
                var bRel = blocked.Diplomacy.MajorRelations[0];
                bRel.AvailableActions = MakeDemandButtons();
                Assert(DemandBundle.Review(blocked.Meta, blocked.Diplomacy.Demands, 3, "StallForTime").Length == 0 &&
                       DemandBundle.Review(blocked.Meta, blocked.Diplomacy.Demands, 3, "AcceptDemands").Length == 0 &&
                       DemandBundle.Review(blocked.Meta, blocked.Diplomacy.Demands, 3, "RefuseDemands").Length == 0,
                    "Unbound 0.6.20 incoming demand must fail DemandBundle.Review.");
                foreach (var opt in bRel.AvailableActions)
                {
                    Assert(!ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(blocked, bRel, opt),
                        $"Uncallable demand option `{opt.Action}` must be suppressed from actionable diplomacy options.");
                }
                Assert(EnginePanelInspector.FormatDemandResponseActions(bRel, view: blocked).Length == 0,
                    "FormatDemandResponseActions must return empty when DemandBundle.Review rejects all responses.");
                string bPanel = EnginePanelInspector.InspectPanel(blocked, "diplomacy", "3");
                Assert(!bPanel.Contains("[INCOMING DEMAND ACTIVE", StringComparison.Ordinal) &&
                       !bPanel.Contains("Accept=available", StringComparison.Ordinal) &&
                       !bPanel.Contains("Refuse=available", StringComparison.Ordinal) &&
                       !bPanel.Contains("Stall=available", StringComparison.Ordinal) &&
                       !bPanel.Contains("`StallForTime` is currently available", StringComparison.Ordinal) &&
                       !bPanel.Contains("`AcceptDemands` immediately surrenders", StringComparison.Ordinal) &&
                       bPanel.Contains("non-live/Invalid row(s) only", StringComparison.Ordinal) &&
                       bPanel.Contains("DemandUnavailable — refresh diplomacy", StringComparison.Ordinal) &&
                       bPanel.Contains("Accept=blocked (DemandUnavailable), Refuse=blocked (DemandUnavailable), Stall=blocked (DemandUnavailable)", StringComparison.Ordinal),
                    "Blocked Invalid-only incoming demand panel mismatch:\n" + bPanel);

                // (b) Native FailureFlags (e.g. DemandRefused) must not be masked by blocked (DemandUnavailable).
                bRel.AvailableActions[1].IsAvailable = false;
                bRel.AvailableActions[1].FailureFlags = "DemandRefused";
                string bMixed = EnginePanelInspector.InspectPanel(blocked, "diplomacy", "3");
                Assert(bMixed.Contains("Refuse=DemandRefused", StringComparison.Ordinal) &&
                       bMixed.Contains("Stall=blocked (DemandUnavailable)", StringComparison.Ordinal),
                    "Native FailureFlags must stay visible alongside blocked DemandUnavailable options:\n" + bMixed);

                // (c) Valid HMAC-bound Status=Invalid-only incoming demand keeps native crisis responses callable
                //     (DemandActionDiffVerifier IL contract), while dropping the misleading ACTIVE header.
                var validInvalid = BuildPeaceView("0.6.20", viewer: 2, peer: 3, turn: 147, frame: 510);
                var boundRow = new DemandDto { Index = 0, InitiatorEmpireIndex = 3, TargetEmpireIndex = 2, GrievanceType = "OppressingTheFaithful",
                    Status = "Invalid", TargetGainType = "Territory", TargetTerritoryIndex = 10, GrievanceCount = 1, TurnCreated = 146 };
                Assert(DemandIdentity.Bind(validInvalid.Meta, boundRow, 0, "sr24-test-secret"),
                    "DemandIdentity.Bind must succeed for valid met peer claim.");
                validInvalid.Diplomacy.Demands = new List<DemandDto> { boundRow };
                var vRel = validInvalid.Diplomacy.MajorRelations[0];
                vRel.AvailableActions = MakeDemandButtons();
                Assert(DemandBundle.Review(validInvalid.Meta, validInvalid.Diplomacy.Demands, 3, "StallForTime").Length > 0,
                    "HMAC-bound Invalid-only demand must remain reviewable per native HasDemandsAgainstMe contract.");
                foreach (var opt in vRel.AvailableActions)
                {
                    Assert(ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(validInvalid, vRel, opt),
                        $"Reviewable bound Invalid-only demand option `{opt.Action}` must remain callable.");
                }
                string vPanel = EnginePanelInspector.InspectPanel(validInvalid, "diplomacy", "3");
                Assert(!vPanel.Contains("[INCOMING DEMAND ACTIVE", StringComparison.Ordinal) &&
                       !vPanel.Contains(boundRow.IncomingReference, StringComparison.Ordinal) &&
                       vPanel.Contains("non-live/Invalid row(s) only", StringComparison.Ordinal) &&
                       vPanel.Contains("native embassy still offers crisis response", StringComparison.Ordinal) &&
                       vPanel.Contains("Accept=available, Refuse=available, Stall=available", StringComparison.Ordinal),
                    "Valid HMAC-bound Invalid-only demand panel mismatch:\n" + vPanel);

                // (d) Outbound WithdrawDemands blocked by future TurnCreated suppresses WS preview & actionable flag.
                var outBlocked = BuildPeaceView("0.6.20", viewer: 2, peer: 3, turn: 147, frame: 520);
                outBlocked.Diplomacy.Demands = new List<DemandDto>
                {
                    new() { Index = 0, InitiatorEmpireIndex = 2, TargetEmpireIndex = 3, GrievanceType = "BorderFriction",
                        Status = "Valid", TargetGainType = "Territory", TargetTerritoryIndex = 12, GrievanceCount = 1, TurnCreated = 150 }
                };
                var oRel = outBlocked.Diplomacy.MajorRelations[0];
                oRel.AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "WithdrawDemands", IsAvailable = true, CanAfford = true,
                        MyWarSupportGain = -5f, MyWarSupportGainExact = -5m, FailureFlags = "None" }
                };
                Assert(!ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(outBlocked, oRel, oRel.AvailableActions[0]),
                    "Unreviewable WithdrawDemands must be suppressed.");
                string oPanel = EnginePanelInspector.InspectPanel(outBlocked, "diplomacy", "3");
                Assert(oPanel.Contains("WithdrawDemands=blocked (DemandUnavailable)", StringComparison.Ordinal) &&
                       !oPanel.Contains("preview MyWS=", StringComparison.Ordinal),
                    "Blocked WithdrawDemands must disclose DemandUnavailable and omit WS preview:\n" + oPanel);

                // (e) Legacy empty-Demands fallback preserves Patrol #188 wording verbatim.
                var legacy = BuildPeaceView("0.6.3", viewer: 2, peer: 3, turn: 41, frame: 90);
                legacy.Diplomacy.MajorRelations[0].AvailableActions = MakeDemandButtons();
                string lPanel = EnginePanelInspector.InspectPanel(legacy, "diplomacy", "3");
                Assert(lPanel.Contains("[INCOMING DEMAND ACTIVE from Empire #3]", StringComparison.Ordinal) &&
                       lPanel.Contains("Accept=available, Refuse=available, Stall=available", StringComparison.Ordinal),
                    "Legacy empty-Demands fallback must remain unchanged:\n" + lPanel);
            });

            run("SR24-DiploEra-2 (SR23r2-A FB#4): ObsoleteGain clarifies expiry/obsolescence vs active renounce payout", () =>
            {
                var v = BuildPeaceView("0.6.20", viewer: 3, peer: 1, turn: 148, frame: 600);
                v.Diplomacy.Grievances = new List<GrievanceDto>
                {
                    new() { Index = 3, AggrievedEmpireIndex = 3, OffenderEmpireIndex = 1, GrievanceType = "NotJoiningWar",
                        Status = "Active", TargetGainType = "DiplomaticAction", TurnCreated = 140, ObsoleteGainExact = 1280m },
                    new() { Index = 4, AggrievedEmpireIndex = 3, OffenderEmpireIndex = 1, GrievanceType = "Trespassing",
                        Status = "Active", TargetGainType = "Territory", TargetTerritoryIndex = 15, TurnCreated = 142 }
                };
                string panel = EnginePanelInspector.InspectPanel(v, "diplomacy", "1");
                Assert(panel.Contains("ObsoleteGain=`1280` Money (expiry/obsolescence figure; distinct from active renounce payout)", StringComparison.Ordinal),
                    "Grievance panel must preserve ObsoleteGain prefix and distinguish expiry/obsolescence from renounce payout:\n" + panel);
                int idx4 = panel.IndexOf("Trespassing", StringComparison.Ordinal);
                Assert(idx4 >= 0 && !panel.Substring(idx4).Contains("ObsoleteGain=", StringComparison.Ordinal),
                    "Grievance with null ObsoleteGainExact must omit ObsoleteGain tag:\n" + panel);
            });

            run("SR24-DiploEra-3: Line caps, exact LF EOL, zero BOM, zero secrets, and zero Python files", () =>
            {
                string root = FindRepoRoot();
                var checks = new[]
                {
                    ("src/HumankindArena.CliHost/Panels/DemandResponses.cs", 400),
                    ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.MinorHelpers.cs", 980),
                    ("src/HumankindArena.Orchestrator/Tests/SR24DiploEraPatchTests.cs", 250)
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

        private static List<DiplomaticActionOptionDto> MakeDemandButtons() => new()
        {
            new() { Action = "AcceptDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
            new() { Action = "RefuseDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
            new() { Action = "StallForTime", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
        };

        private static EmpireCompleteHumanView BuildPeaceView(string version, int viewer, int peer, int turn, int frame) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = version, GameId = "sr24-g", LoadId = "sr24-l", EmpireIndex = viewer,
                Turn = turn, SandboxFrame = frame, NumberOfMajorEmpires = 4, IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = viewer, IsSelf = true, IsAlive = true },
                    new() { EmpireIndex = peer, IsAlive = true }
                }
            },
            Economy = new EconomyAndResourcesState { MoneyStock = 650f, MoneyStockExact = 650.095m, InfluenceStock = 500f, InfluenceStockExact = 500m },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = viewer,
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = peer, OtherEmpireName = $"Peer{peer}", IsFullyKnown = true, OtherIsAlive = true,
                        IsAtWar = false, DiplomaticState = "Peace",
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
