using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-27 Diplomacy feedback closure suite (diplo-era-eng):
    /// - SR27-DiploEra-1 (SR26-B FB#1): RenounceGrievance diff reports observed treasury delta and
    ///   clarifies prior ObsoleteGain as expiry/obsolescence figure distinct from renounce payout.
    /// - SR27-DiploEra-2 (SR25-B FB#1): FORCE SURRENDER READY discloses WarScore bounding and live
    ///   SubmissionCostExact without fabricating a hardcoded vassalization cost.
    /// - SR27-DiploEra-3 (SR25-B FB#8 &amp; FB#9): Pre-War Impact flags unmounted op="force" while keeping
    ///   DeepRound13A prefixes verbatim; ProposalTimeoutEnds / Exhaustion panels mark active cooldowns
    ///   as advisory without breaking SR11/SR15 pins or adding backticks.
    /// - SR27-DiploEra-4: Line caps (incl. DemandResponses.cs &lt;= 400L), pure LF, 0 BOM, 0 secrets, 0 *.py.
    /// </summary>
    public static class SR27DiploEraPatchTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR27-DiploEra-1 (SR26-B FB#1): RenounceGrievance diff reports observed treasury delta and ObsoleteGain caveat", () =>
            {
                var before = BuildView(turn: 356, frame: 100, atWar: false);
                var after = BuildView(turn: 356, frame: 105, atWar: false);
                before.Economy.MoneyStockExact = 650.095m;
                after.Economy.MoneyStockExact = 650.095m;
                before.Diplomacy.Grievances = new List<GrievanceDto>
                {
                    new()
                    {
                        Index = 4, AggrievedEmpireIndex = 0, OffenderEmpireIndex = 3,
                        GrievanceType = "NotJoiningWar", Status = "Active", TargetGainType = "DiplomaticAction",
                        TurnCreated = 350, ObsoleteGainExact = 960m, Renounced = false, OverridedByDemand = false
                    }
                };
                after.Diplomacy.Grievances = new List<GrievanceDto>
                {
                    new()
                    {
                        Index = 4, AggrievedEmpireIndex = 0, OffenderEmpireIndex = 3,
                        GrievanceType = "NotJoiningWar", Status = "Renounced", TargetGainType = "DiplomaticAction",
                        TurnCreated = 350, ObsoleteGainExact = 960m, Renounced = true, OverridedByDemand = false
                    }
                };
                var cmd = new GameActionCommandDto
                {
                    ActionId = "sr27-ren-4", ActionType = "grievance_action",
                    Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "3", ["grievanceIndex"] = "4", ["action"] = "RenounceGrievance" }
                };
                var ticket = new GameActionResultDto
                {
                    ActionId = "sr27-ren-4", ActionType = "grievance_action", Succeeded = true,
                    OrderType = "OrderExecuteGrievanceAction", OrderResponse = "Valid", PostOrderResponse = "Valid"
                };
                var (outcome, fb) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);
                Assert(outcome == OrderOutcomeKind.Applied &&
                       fb.Contains("ActiveOwnGrievances=`0`", StringComparison.Ordinal) &&
                       fb.Contains("Treasury Money `650.095` -> `650.095` (observed delta `0`).", StringComparison.Ordinal) &&
                       fb.Contains("Prior `ObsoleteGain=960` Money is the expiry/obsolescence figure (distinct from active renounce payout).", StringComparison.Ordinal),
                    $"RenounceGrievance receipt mismatch: {outcome} | {fb}");

                // Null ObsoleteGainExact omits the prior ObsoleteGain clause while keeping treasury delta.
                before.Diplomacy.Grievances[0].ObsoleteGainExact = null;
                after.Diplomacy.Grievances[0].ObsoleteGainExact = null;
                after.Economy.MoneyStockExact = 700.095m;
                var (_, fbNoObs) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);
                Assert(fbNoObs.Contains("observed delta `+50`", StringComparison.Ordinal) &&
                       !fbNoObs.Contains("ObsoleteGain=", StringComparison.Ordinal),
                    "Null ObsoleteGainExact must omit ObsoleteGain note: " + fbNoObs);
            });

            run("SR27-DiploEra-2 (SR25-B FB#1): FORCE SURRENDER READY discloses WarScore bounding and optional SubmissionCostExact", () =>
            {
                var v = BuildView(turn: 356, frame: 200, atWar: true);
                var rel = v.Diplomacy.MajorRelations[0];
                rel.WarScoreStatus = "Direct";
                rel.MyWarScore = 0f;
                rel.TheirWarSupportKnown = true;
                rel.TheirWarSupport = 0f;
                rel.Conflict = new EmbassyConflictDto
                {
                    ViewerEmpireIndex = 0, PartnerEmpireIndex = 3,
                    CrisisStatus = "None", DemandSourcesRead = true, SurrenderSlotsRead = true
                };
                rel.AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "AllowToForceOtherToSurrender", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
                };
                string lineNoCost = EnginePanelInspector.FormatBridgeV063ForceSurrenderStatusLine(v, rel);
                Assert(lineNoCost.Contains("[FORCE SURRENDER READY (Winner-Side)]", StringComparison.Ordinal) &&
                       lineNoCost.Contains("Terms are bounded by current WarScore (0/no eligible terms yields white peace only).", StringComparison.Ordinal) &&
                       !lineNoCost.Contains("VassalizeCost=", StringComparison.Ordinal),
                    "FORCE SURRENDER READY (null cost) mismatch: " + lineNoCost);

                rel.SubmissionCostExact = 25m;
                string lineWithCost = EnginePanelInspector.FormatBridgeV063ForceSurrenderStatusLine(v, rel);
                Assert(lineWithCost.Contains("VassalizeCost=`25`", StringComparison.Ordinal) &&
                       lineWithCost.Contains("Terms are bounded by current WarScore (0/no eligible terms yields white peace only).", StringComparison.Ordinal),
                    "FORCE SURRENDER READY (with cost) mismatch: " + lineWithCost);
            });

            run("SR27-DiploEra-3 (SR25-B FB#8 & FB#9): Pre-War unmounted op=\"force\" note and advisory ProposalCooldown", () =>
            {
                // FB#8: unmounted op="force" adds disclosure while preserving DeepRound13A prefix.
                var warView = BuildView(turn: 359, frame: 300, atWar: true);
                var warRel = warView.Diplomacy.MajorRelations[0];
                warRel.WarScoreStatus = "Direct";
                warRel.KnownPartnerCityTerritoryCount = 3;
                string unmounted = EnginePanelInspector.FormatPreWarImpactLine(warView, warRel);
                Assert(unmounted.Contains("SubmissionCost=unavailable until draft opens (call surrender_terms(empireId=3, op=\"force\", submit=false) for exact engine quote; formula in rules/diplomacy)", StringComparison.Ordinal) &&
                       unmounted.Contains("[op=\"force\" not currently mounted until force-surrender unlocks]", StringComparison.Ordinal),
                    "Unmounted op=\"force\" disclosure mismatch: " + unmounted);

                warRel.AvailableActions.Add(new DiplomaticActionOptionDto { Action = "AllowToForceOtherToSurrender", IsAvailable = true, CanAfford = true, FailureFlags = "None" });
                string mounted = EnginePanelInspector.FormatPreWarImpactLine(warView, warRel);
                Assert(!mounted.Contains("not currently mounted", StringComparison.Ordinal),
                    "Mounted AllowToForceOtherToSurrender must omit unmounted warning: " + mounted);

                // FB#9: advisory cooldown note on FormatEmbassyAccess & LateWarTelemetryPanels (zero extra backticks).
                warRel.ViewerAccess = new EmbassyAccessDto { ViewerEmpireIndex = 0, PartnerEmpireIndex = 3, ProposalTimeoutEndTurn = 364 };
                string access = EnginePanelInspector.FormatEmbassyAccess(warView, warRel, compact: false);
                Assert(access.Contains("ProposalCooldownEnds=T364: can propose again after this turn; not an expiring treaty", StringComparison.Ordinal) &&
                       access.Contains("advisory native embassy timer (does not block every proposal verb; check Available diplomacy Actions / CanAfford per verb)", StringComparison.Ordinal),
                    "FormatEmbassyAccess advisory timer mismatch: " + access);

                var exh = new LateWarTelemetryDto
                {
                    ViewerEmpireIndex = 0, Turn = 359, SandboxFrame = 300,
                    DiplomaticExhaustionAndLogs = new List<BilateralWarExhaustionDto>
                    {
                        new() { OtherEmpireIndex = 3, TimeoutEndTurn = 364, NumberOfTurnsBeforeCanProposeAgain = 4, WarScoreGlobalMultiplierExact = 1m },
                        new() { OtherEmpireIndex = 2, TimeoutEndTurn = 358, NumberOfTurnsBeforeCanProposeAgain = 0, WarScoreGlobalMultiplierExact = 1m }
                    }
                };
                var sbActive = new StringBuilder();
                var sbExpired = new StringBuilder();
                LateWarTelemetryPanels.AppendDiplomaticExhaustionAndLogs(sbActive, exh, 3);
                LateWarTelemetryPanels.AppendDiplomaticExhaustionAndLogs(sbExpired, exh, 2);
                string activeStr = sbActive.ToString();
                string expiredStr = sbExpired.ToString();
                Assert(activeStr.Contains("TurnsBeforeCanProposeAgain=`4`, OwnWarScoreGlobalMult=`1` [Advisory timer: check Available diplomacy Actions / CanAfford per verb; does not necessarily block ProposeEndWarTreaty]", StringComparison.Ordinal) &&
                       !expiredStr.Contains("[Advisory timer:", StringComparison.Ordinal),
                    "Exhaustion advisory timer mismatch:\nActive: " + activeStr + "\nExpired: " + expiredStr);
            });

            run("SR27-DiploEra-4: Line caps, exact LF EOL, zero BOM, zero secrets, and zero Python files", () =>
            {
                string root = FindRepoRoot();
                var checks = new[]
                {
                    ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/DemandActionDiffVerifier.cs", 970),
                    ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.MinorHelpers.cs", 980),
                    ("src/HumankindArena.CliHost/Panels/WarAndVassalPanels.cs", 970),
                    ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Minor.cs", 975),
                    ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs", 970),
                    ("src/HumankindArena.CliHost/Panels/DemandResponses.cs", 400),
                    ("src/HumankindArena.Orchestrator/Tests/SR27DiploEraPatchTests.cs", 250)
                };
                string secretPrefix = "sk-" + "st-";
                foreach (var (relPath, maxLines) in checks)
                {
                    string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                    byte[] raw = File.ReadAllBytes(full);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), $"{relPath} must have 0 BOM.");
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

        private static EmpireCompleteHumanView BuildView(int turn, int frame, bool atWar) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", GameId = "sr27-g", LoadId = "sr27-l", EmpireIndex = 0,
                Turn = turn, SandboxFrame = frame, NumberOfMajorEmpires = 4, IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, IsSelf = true, IsAlive = true },
                    new() { EmpireIndex = 3, IsAlive = true }
                }
            },
            UnavailableSections = new List<string>(),
            Economy = new EconomyAndResourcesState { MoneyStock = 650f, MoneyStockExact = 650.095m, InfluenceStock = 500f, InfluenceStockExact = 500m },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = 0,
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = 3, OtherEmpireName = "Peer3", IsFullyKnown = true, OtherIsAlive = true,
                        IsAtWar = atWar, DiplomaticState = atWar ? "War" : "Peace",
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
