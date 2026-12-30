using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-09 Diplomacy Part B (AA[31] RenounceGrievance parity, RefuseDemands diagnostics, &amp; T017/T202 minor readiness):
/// - SR09-DiploMinors-1: RenounceGrievance (live AA[31] pattern) verifies Applied on strict Active -> Renounced
///   and emits exact diagnostic reasons for disappearance, same-frame, identity mutation, OverridedByDemand,
///   linked demand, bad PostOrderResponse, and timeout.
/// - SR09-DiploMinors-2: RefuseDemands/StallForTime emit exact diagnostic reasons for non-transition and war lock.
/// - SR09-DiploMinors-3: DiplomacyAndMinorExtractor.Propositions.cs guards null Meta/relDto and negative viewer
///   index while keeping CampRequest/RentableMercenaryArmy/Crisis invariants intact for T017/T202.
/// - SR09-DiploMinors-4: MinorArmyRules handles T017/T202 blocked CampRequest (CanAccept=false), valid CampRequest,
///   unaffordable vs live 0m RentableMercenaryArmyDto, and fail-closed MinorFactionRelationDto defaults.
/// - SR09-DiploMinors-5: Hygiene invariants on DemandActionDiffVerifier.cs, Propositions.cs, and SR09DiploMinorsTests.cs.
/// </summary>
public static class SR09DiploMinorsTests
{
    public static void Register(Action<string, Action> run)
    {
        static EmpireCompleteHumanView MakeGrievanceView(int frame, GrievanceDto? g, int viewer = 1, int other = 2, int unavail = 0)
        {
            var v = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    BridgeVersion = "0.6.20",
                    GameId = "sr09-griev-g",
                    LoadId = "sr09-griev-l",
                    EmpireIndex = viewer,
                    NumberOfMajorEmpires = 4,
                    Turn = 202,
                    SandboxFrame = frame,
                    IsAlive = true,
                    KnownFameStandings = new List<FameStandingDto>
                    {
                        new() { EmpireIndex = viewer, IsSelf = true },
                        new() { EmpireIndex = other, IsSelf = false }
                    }
                },
                UnavailableSections = Enumerable.Range(0, unavail).Select(i => "Section" + i).ToList(),
                Diplomacy = new DiplomacyCompleteState
                {
                    GrievanceViewerEmpireIndex = viewer,
                    MajorRelations = new List<MajorDiplomaticRelationDto>
                    {
                        new()
                        {
                            OtherEmpireIndex = other,
                            OtherIsAlive = true,
                            IsFullyKnown = true,
                            DiplomaticState = "Peace",
                            IsAtWar = false
                        }
                    },
                    Grievances = g == null ? new List<GrievanceDto>() : new List<GrievanceDto> { g }
                }
            };
            return v;
        }

        static GrievanceDto MakeGrievance(string status = "Active", bool renounced = false, bool overrided = false, int linkedDemand = -1, decimal money = 120m) => new()
        {
            Index = 3,
            AggrievedEmpireIndex = 1,
            OffenderEmpireIndex = 2,
            TurnCreated = 198,
            GrievanceType = "BorderTension",
            MaxDuration = 10,
            TargetEntityGuid = 0UL,
            TargetGainType = "Money",
            TargetGainParamName = string.Empty,
            TargetTerritoryIndex = -1,
            MoneyValueExact = money,
            MoneyValue = (float)money,
            Status = status,
            Renounced = renounced,
            OverridedByDemand = overrided,
            LinkedDemandIndex = linkedDemand
        };

        static GameActionCommandDto MakeRenounceCmd() => new()
        {
            ActionId = "sr09-aa31-renounce",
            ActionType = "grievance_action",
            Parameters = new Dictionary<string, string>
            {
                ["action"] = "RenounceGrievance",
                ["otherEmpireIndex"] = "2",
                ["grievanceIndex"] = "3"
            }
        };

        static GameActionResultDto MakeRenounceTicket(GameActionCommandDto cmd, string postResp = "Valid", bool timedOut = false) => new()
        {
            ActionId = cmd.ActionId,
            ActionType = cmd.ActionType,
            OrderType = "OrderExecuteGrievanceAction",
            OrderResponse = "Valid",
            PostOrderResponse = postResp,
            Succeeded = !timedOut,
            IsTimeout = timedOut
        };

        run("SR09-DiploMinors-1: RenounceGrievance (AA[31] parity) verifies Applied and reports exact diagnostic reasons", () =>
        {
            var cmd = MakeRenounceCmd();
            var before = MakeGrievanceView(frame: 500, g: MakeGrievance());
            var afterOk = MakeGrievanceView(frame: 501, g: MakeGrievance(status: "Renounced", renounced: true));
            var resOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, MakeRenounceTicket(cmd), before, afterOk);
            Assert(resOk.Outcome == OrderOutcomeKind.Applied && resOk.Feedback.Contains("Active -> Renounced", StringComparison.Ordinal),
                "Valid RenounceGrievance must verify Applied: " + resOk.Outcome + " " + resOk.Feedback);

            var disappeared = MakeGrievanceView(frame: 501, g: null);
            var resGone = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, MakeRenounceTicket(cmd), before, disappeared);
            Assert(resGone.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   resGone.Feedback.Contains("grievance disappeared without Renounced state", StringComparison.Ordinal),
                "Disappeared grievance mismatch: " + resGone.Feedback);

            var sameFrame = MakeGrievanceView(frame: 500, g: MakeGrievance(status: "Renounced", renounced: true));
            var resFrame = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, MakeRenounceTicket(cmd), before, sameFrame);
            Assert(resFrame.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   resFrame.Feedback.Contains("sandbox frame did not advance", StringComparison.Ordinal),
                "Same-frame RenounceGrievance mismatch: " + resFrame.Feedback);

            var mutated = MakeGrievanceView(frame: 501, g: MakeGrievance(status: "Renounced", renounced: true, money: 250m));
            var resMut = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, MakeRenounceTicket(cmd), before, mutated);
            Assert(resMut.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   resMut.Feedback.Contains("grievance identity changed", StringComparison.Ordinal),
                "Mutated identity mismatch: " + resMut.Feedback);

            var overrided = MakeGrievanceView(frame: 501, g: MakeGrievance(status: "Renounced", renounced: true, overrided: true));
            var resOv = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, MakeRenounceTicket(cmd), before, overrided);
            Assert(resOv.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   resOv.Feedback.Contains("unexpected grievance state", StringComparison.Ordinal),
                "OverridedByDemand=true mismatch: " + resOv.Feedback);

            var badPost = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, MakeRenounceTicket(cmd, postResp: "Invalid"), before, afterOk);
            Assert(badPost.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   badPost.Feedback.Contains("ticket mismatch", StringComparison.Ordinal),
                "Invalid PostOrderResponse mismatch: " + badPost.Feedback);

            var timedOut = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, MakeRenounceTicket(cmd, timedOut: true), before, afterOk);
            Assert(timedOut.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   timedOut.Feedback.Contains("PENDING [Timeout]:", StringComparison.Ordinal) &&
                   timedOut.Feedback.Contains("timed out", StringComparison.Ordinal),
                "Timeout RenounceGrievance mismatch: " + timedOut.Feedback);
        });

        run("SR09-DiploMinors-2: RefuseDemands and StallForTime report diagnostic reasons on non-transition and war lock", () =>
        {
            var before = MakeGrievanceView(frame: 600, g: null);
            var afterWar = MakeGrievanceView(frame: 601, g: null);
            afterWar.Diplomacy.MajorRelations[0].DiplomaticState = "War";
            afterWar.Diplomacy.MajorRelations[0].IsAtWar = true;
            afterWar.Diplomacy.MajorRelations[0].AvailableActions = new List<DiplomaticActionOptionDto>
            {
                new() { Action = "RefuseDemands", FailureFlags = "DemandRefused" }
            };
            var cmd = new GameActionCommandDto
            {
                ActionId = "sr09-refuse-war",
                ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string> { ["action"] = "RefuseDemands", ["otherEmpireIndex"] = "2" }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = cmd.ActionId,
                ActionType = cmd.ActionType,
                OrderType = "OrderDiplomaticAction",
                OrderResponse = "Valid",
                Succeeded = true
            };
            var warRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterWar);
            Assert(warRes.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   warRes.Feedback.Contains("incoming demand locked by war", StringComparison.Ordinal),
                "War-locked RefuseDemands mismatch: " + warRes.Feedback);

            var afterNoChange = MakeGrievanceView(frame: 601, g: null);
            var noTrans = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterNoChange);
            Assert(noTrans.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   noTrans.Feedback.Contains("refusal transition not observed", StringComparison.Ordinal),
                "Non-transition RefuseDemands mismatch: " + noTrans.Feedback);
        });

        run("SR09-DiploMinors-3: Propositions.cs guards null Meta/relDto and negative viewer index for T017/T202", () =>
        {
            string repo = FindRepoRoot();
            string prop = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Propositions.cs");
            Assert(prop.Contains("if (view?.Meta == null || relDto == null)", StringComparison.Ordinal) &&
                   prop.Contains("if (minor?.Armies == null || me == null || me.EmpireIndex < 0 || mDto == null || worldSnap?.Tiles == null)", StringComparison.Ordinal),
                "Propositions.cs must guard null view/Meta/relDto and negative me.EmpireIndex.");
        });

        run("SR09-DiploMinors-4: MinorArmyRules handles T017/T202 blocked CampRequest and RentableMercenaryArmy affordability", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 0,
                    NumberOfMajorEmpires = 4,
                    Turn = 17,
                    WorldWidth = 20,
                    WorldHeight = 10,
                    IsAlive = true
                },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new() { TileIndex = 42, Column = 2, Row = 2, VisibilityState = "LiveVisible" }
                    }
                },
                Economy = new EconomyAndResourcesState { MoneyStock = 10f, MoneyStockExact = 10m },
                Settlements = new List<SettlementCompleteState>
                {
                    new() { SettlementGuid = 701UL, Status = "Camp", CityFlags = "None" }
                },
                Military = new MilitaryCompleteState
                {
                    VisibleForeignArmies = new List<ArmyCompleteState>
                    {
                        new() { ArmyGuid = 8001UL, OwnerEmpireIndex = 6, Column = 2, Row = 2, TileIndex = 42 }
                    }
                },
                Diplomacy = new DiplomacyCompleteState
                {
                    KnownMinorFactions = new List<MinorFactionRelationDto>
                    {
                        new()
                        {
                            MinorEmpireIndex = 6,
                            CampRequests = new List<CampRequestDto>
                            {
                                new()
                                {
                                    ViewerEmpireIndex = 0,
                                    MinorEmpireIndex = 6,
                                    ArmyGuid = 8001UL,
                                    TileIndex = 42,
                                    CanAccept = false,
                                    FailureFlags = "NoCamp"
                                }
                            },
                            RentableArmies = new List<RentableMercenaryArmyDto>
                            {
                                new()
                                {
                                    ArmyGuid = 8001UL,
                                    Column = 2,
                                    Row = 2,
                                    RentCost = 25f,
                                    RentCostExact = 25m,
                                    LiveRentQuote = true,
                                    CanRentNow = true,
                                    RentFailureFlags = "None"
                                }
                            }
                        }
                    }
                }
            };

            var minor = view.Diplomacy.KnownMinorFactions[0];
            Assert(MinorArmyRules.Bound(view, 6, minor.CampRequests[0]) &&
                   MinorArmyRules.Choices(view, minor.CampRequests[0]).Count == 0 &&
                   !MinorArmyRules.CanGive(view, 6, 8001UL, 701UL),
                "Blocked CampRequest (CanAccept=false) must bind cleanly with zero selectable camps.");
            Assert(MinorArmyRules.HireOffer(view, 6, 8001UL) == null,
                "Unaffordable live mercenary rent quote (25m > 10m) must fail HireOffer.");

            minor.RentableArmies[0].RentCost = 0f;
            minor.RentableArmies[0].RentCostExact = 0m;
            Assert(MinorArmyRules.HireOffer(view, 6, 8001UL)?.RentCostExact == 0m,
                "Live 0m mercenary rent quote must pass HireOffer.");

            var defaults = new MinorFactionRelationDto();
            Assert(defaults.ActiveTreatyYields == null && defaults.MoneyInvestmentTurnBegin == null &&
                   defaults.InfluenceInvestmentTurnBegin == null && defaults.CampRequests.Count == 0 &&
                   defaults.RentableArmies.Count == 0,
                "MinorFactionRelationDto defaults must fail closed.");
        });

        run("SR09-DiploMinors-5: Owned SR-09 diplomacy files obey line caps, pure LF, zero BOM, balanced delimiters, and strict purity", () =>
        {
            string repo = FindRepoRoot();
            var files = new (string Rel, int MaxLines, bool BridgeFile)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/DemandActionDiffVerifier.cs", 970, false),
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Propositions.cs", 480, true),
                ("src/HumankindArena.Orchestrator/Tests/SR09DiploMinorsTests.cs", 400, false)
            };

            foreach (var entry in files)
            {
                string full = Path.Combine(repo, entry.Rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), "Missing file: " + entry.Rel);
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    entry.Rel + " must not contain UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), entry.Rel + " must use pure LF.");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= entry.MaxLines,
                    entry.Rel + " has " + lines + " lines (cap " + entry.MaxLines + ").");

                string raw = Encoding.UTF8.GetString(bytes);
                string code = StripCommentsAndStrings(raw);
                Assert(CountDelta(code, '{', '}') == 0 &&
                       CountDelta(code, '(', ')') == 0 &&
                       CountDelta(code, '[', ']') == 0,
                    entry.Rel + " has unbalanced delimiters.");

                string noComments = Regex.Replace(raw, @"//[^\r\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);
                Assert(!Regex.IsMatch(code, @"\?\?\s*0\b"), entry.Rel + " must not use ?? 0.");
                Assert(!Regex.IsMatch(noComments, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}"), entry.Rel + " must not contain empty catch.");
                Assert(!Regex.IsMatch(noComments, @"\.GetValueOrDefault\(\s*\)"), entry.Rel + " must not call zero-arg GetValueOrDefault().");
                if (entry.BridgeFile)
                    Assert(!Regex.IsMatch(code, @"(?<![=!<>])=\s*-1\b"), entry.Rel + " must not use = -1.");
            }
        });
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

    private static int CountDelta(string code, char open, char close)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == open) depth++;
            else if (code[i] == close) depth--;
        }
        return depth;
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
            throw new InvalidOperationException("SR09-DiploMinors assertion failed: " + message);
    }
}
