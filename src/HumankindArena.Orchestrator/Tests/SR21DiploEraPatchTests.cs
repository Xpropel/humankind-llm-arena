using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-21 Diplomacy/Civics feedback closure suite (diplo-era-eng):
    /// - SR21-DiploEra-1 (SR20r2-A BF#1): LiveSocietyReadout exposes adjacent ideology band bonuses and
    ///   inactive band descriptor IDs (when present) without disturbing DeepRound08D formatting.
    /// - SR21-DiploEra-2 (SR20r2-C BF#1): DemandResponses marks UnderMyInfluence / Territory demands
    ///   targeting viewer-own Capital/City MainTerritory or AttachedTerritory (zero FoW leak, no unverified rule claim).
    /// - SR21-DiploEra-3 (SR20r2-D BF#1): AcceptDemands preview and DemandActionDiffVerifier clarify that
    ///   MyWS delta may be deferred or cleared on CrisisStatus reset (never guaranteed immediate in-frame).
    /// - SR21-DiploEra-4: Line caps, pure LF, zero BOM, zero secrets, and hygiene across SR-21 files.
    /// </summary>
    public static class SR21DiploEraPatchTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR21-DiploEra-1 (SR20r2-A BF#1): Adjacent ideology band bonuses and BandDetails descriptor IDs", () =>
            {
                var cc = new CultureAndCivicsState
                {
                    AxesUnlocked = true,
                    CombinationUnlocked = true,
                    ActiveCombination = "Default",
                    CivicEffectsPopulatedByBridge = true,
                    IdeologicalAxes = new List<IdeologicalAxisDto>
                    {
                        new()
                        {
                            AxisName = "Order",
                            LocalizedAxisName = "Order",
                            OrientationName = "Authority",
                            Value = -6,
                            SectionIndex = 1,
                            IsActive = true,
                            Sections = new List<IdeologySectionDto>
                            {
                                new()
                                {
                                    Orientation = "Authority", SectionIndex = 0, Minimum = -10, Maximum = -7,
                                    PublicDescriptors = new List<string> { "Effect_EmpireBonus_Ideology_Order_Left02" },
                                    EffectLines = new List<string> { "+4 Influence on all Cities" }
                                },
                                new()
                                {
                                    Orientation = "Authority", SectionIndex = 1, Minimum = -6, Maximum = -3,
                                    PublicDescriptors = new List<string> { "Effect_EmpireBonus_Ideology_Order_Left01" },
                                    EffectLines = new List<string> { "+5 Stability on all Cities", "+2 Influence on all Cities" }
                                },
                                new()
                                {
                                    Orientation = "Neutral", SectionIndex = 2, Minimum = -2, Maximum = 2,
                                    PublicDescriptors = new List<string> { "Effect_EmpireBonus_Ideology_Order_Middle01" },
                                    EffectLines = new List<string> { "+10 Stability on all Cities" }
                                }
                            }
                        }
                    }
                };

                string compact = LiveSocietyReadout.Summary(cc, detailed: false, liveView: true);
                string detailed = LiveSocietyReadout.Summary(cc, detailed: true, liveView: true);
                Assert(compact.Contains("lower at -7 (-1), higher at -2 (+4)", StringComparison.Ordinal) &&
                       compact.Contains("AdjacentBonuses: lower (Authority [-10..-7]): +4 Influence on all Cities", StringComparison.Ordinal) &&
                       compact.Contains("higher (Neutral [-2..+2]): +10 Stability on all Cities", StringComparison.Ordinal),
                    "Compact ideology summary must expose adjacent bonuses alongside thresholds:\n" + compact);
                Assert(detailed.Contains("Inactive bands:", StringComparison.Ordinal) &&
                       detailed.Contains("[id=Effect_EmpireBonus_Ideology_Order_Left02]", StringComparison.Ordinal) &&
                       detailed.Contains("BandDetails:", StringComparison.Ordinal) &&
                       detailed.Contains("+4 Influence on all Cities", StringComparison.Ordinal),
                    "Detailed civics summary must include BandDetails and exact descriptor IDs:\n" + detailed);
            });

            run("SR21-DiploEra-2 (SR20r2-C BF#1): Territory demand impact note identifies own Capital Main/Attached territory", () =>
            {
                var v = BuildView(turn: 147, frame: 700, myWs: 50f, theirWs: 40f);
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 1820UL,
                    Name = "Sidon",
                    Status = "City",
                    IsCapital = true,
                    MainTerritoryIndex = 40,
                    AttachedTerritoryIndices = new List<int> { 39 }
                });
                v.Map = new MapVisionState
                {
                    ExploredTerritories = new List<TerritoryCompleteState>
                    {
                        new() { TerritoryIndex = 40, Name = "Arcalis", OwnerEmpireIndex = 0 },
                        new() { TerritoryIndex = 39, Name = "Pipirima", OwnerEmpireIndex = 0 }
                    }
                };
                v.Diplomacy.Demands.Add(new DemandDto
                {
                    Index = 1, InitiatorEmpireIndex = 2, TargetEmpireIndex = 0,
                    GrievanceType = "UnderMyInfluence", TargetGainType = "Territory",
                    TargetTerritoryIndex = 40, Status = "Valid", TurnCreated = 145
                });
                v.Diplomacy.Demands.Add(new DemandDto
                {
                    Index = 2, InitiatorEmpireIndex = 2, TargetEmpireIndex = 0,
                    GrievanceType = "UnderMyInfluence", TargetGainType = "Territory",
                    TargetTerritoryIndex = 39, Status = "Valid", TurnCreated = 146
                });

                string panel = string.Join("\n", EnginePanelInspector.FormatPerEmpireDemandsLines(v, v.Diplomacy.MajorRelations[0], "- "));
                Assert(panel.Contains("OWN CAPITAL MainTerritory: Sidon (cityId=1820)", StringComparison.Ordinal) &&
                       panel.Contains("not pre-simulated pre-order", StringComparison.Ordinal) &&
                       panel.Contains("OWN CAPITAL AttachedTerritory: Sidon (cityId=1820)", StringComparison.Ordinal),
                    "Demand lines must flag own Capital MainTerritory and AttachedTerritory honestly:\n" + panel);

                // Unexplored territory must NOT leak own settlement info when fogged on >= 0.6.17.
                v.Map.ExploredTerritories.Clear();
                string hidden = DemandResponses_CheckUnexplored(v);
                Assert(!hidden.Contains("Sidon", StringComparison.Ordinal),
                    "Unexplored territory must never leak own settlement name: " + hidden);
            });

            run("SR21-DiploEra-3 (SR20r2-D BF#1): AcceptDemands preview and diff clarify deferred/reset WS delta", () =>
            {
                var before = BuildView(turn: 296, frame: 100, myWs: 31f, theirWs: 100f);
                var after = BuildView(turn: 296, frame: 105, myWs: 31f, theirWs: 100f);
                var demand = new DemandDto
                {
                    Index = 5, InitiatorEmpireIndex = 2, TargetEmpireIndex = 0,
                    GrievanceType = "UnderMyInfluence", TargetGainType = "Money",
                    GrievanceCount = 1, MoneyValue = 100f, MoneyValueExact = 100m, Status = "Valid", TurnCreated = 294
                };
                Assert(DemandIdentity.Bind(before.Meta, demand, nativeSlot: 5, secret: "sr21-test-secret"),
                    "Test incoming demand must bind a valid 0.6.20 IncomingReference.");
                before.Diplomacy.Demands.Add(demand);
                before.Diplomacy.MajorRelations[0].AvailableActions.Add(new DiplomaticActionOptionDto
                {
                    Action = "AcceptDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None",
                    MyWarSupportGain = 10f, MyWarSupportGainExact = 10m
                });
                before.Diplomacy.MajorRelations[0].Conflict = new EmbassyConflictDto { ViewerEmpireIndex = 0, PartnerEmpireIndex = 2, CrisisStatus = "OnGoing", MustAnswerEnforcedDemand = true, DemandSourcesRead = true };
                after.Diplomacy.MajorRelations[0].Conflict = new EmbassyConflictDto { ViewerEmpireIndex = 0, PartnerEmpireIndex = 2, CrisisStatus = "None", MustAnswerEnforcedDemand = false, DemandSourcesRead = true };

                string tag = EnginePanelInspector.FormatDiplomaticActionDestinationTag(before.Diplomacy.MajorRelations[0].AvailableActions[0]);
                Assert(tag.Contains("WS delta may be deferred or cleared on CrisisStatus reset", StringComparison.Ordinal),
                    "AcceptDemands destination tag must clarify WS timing: " + tag);

                string review = DemandBundle.Review(before.Meta, before.Diplomacy.Demands, 2, "AcceptDemands");
                Assert(review.Length == 64, "AcceptDemands review hash must be 64-char SHA-256 hex, got: " + review);
                var cmd = new GameActionCommandDto
                {
                    ActionId = "sr21-accept",
                    ActionType = "diplomatic_action",
                    Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "2", ["action"] = "AcceptDemands", ["review"] = review }
                };
                var ticket = new GameActionResultDto { Succeeded = true, OrderType = "OrderDiplomaticAction", OrderResponse = "Valid", PostOrderResponse = "Valid" };
                var (outcome, fb) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);
                Assert(outcome == OrderOutcomeKind.Applied &&
                       fb.Contains("WarSupport(E2): Mine=`31 -> 31`, Theirs=`100 -> 100`", StringComparison.Ordinal) &&
                       fb.Contains("DiplomaticMoralHelper.Register", StringComparison.Ordinal) &&
                       fb.Contains("not guaranteed immediate in-frame", StringComparison.Ordinal),
                    "AcceptDemands diff must keep WarSupport line and explain unchanged MyWS vs +10 preview, got: " + outcome + " | " + fb);
            });

            run("SR21-DiploEra-4: Line caps, pure LF, zero BOM, and zero secrets on SR-21 diplo-era-eng files", () =>
            {
                string root = FindRepoRoot();
                var targets = new (string Rel, int MaxLines)[]
                {
                    ("src/HumankindArena.CliHost/Panels/LiveSocietyReadout.cs", 980),
                    ("src/HumankindArena.CliHost/Panels/DemandResponses.cs", 400),
                    ("src/HumankindArena.CliHost/Panels/WarAndVassalPanels.cs", 970),
                    ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/DemandActionDiffVerifier.cs", 970),
                    ("src/HumankindArena.Orchestrator/Tests/SR21DiploEraPatchTests.cs", 1000)
                };
                var secret = new Regex(@"sk-" + @"st-");
                foreach (var (rel, maxLines) in targets)
                {
                    byte[] raw = File.ReadAllBytes(Path.Combine(root, rel));
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " has UTF-8 BOM.");
                    string txt = Utf8NoBom.GetString(raw);
                    Assert(!txt.Contains('\r'), rel + " must stay pure LF.");
                    int count = txt.Split('\n').Length - (txt.EndsWith('\n') ? 1 : 0);
                    Assert(count <= maxLines, $"{rel} has {count}L > {maxLines}L cap.");
                    Assert(!secret.IsMatch(txt), rel + " matched secret prefix.");
                }
            });
        }

        private static string DemandResponses_CheckUnexplored(EmpireCompleteHumanView v) =>
            EnginePanelInspector.FormatTerritoryDemandImpactNote(v, v.Diplomacy.Demands[0]);

        private static EmpireCompleteHumanView BuildView(int turn, int frame, float myWs, float theirWs) => new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                LoadId = "sr21-l",
                EmpireIndex = 0,
                Turn = turn,
                SandboxFrame = frame,
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = 0, IsSelf = true }, new() { EmpireIndex = 2 } }
            },
            Economy = new EconomyAndResourcesState { MoneyStock = 500f, MoneyStockExact = 500m, InfluenceStock = 500f, InfluenceStockExact = 500m },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = 0,
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = 2,
                        OtherEmpireName = "Peer2",
                        IsFullyKnown = true,
                        OtherIsAlive = true,
                        IsAtWar = false,
                        DiplomaticState = "Peace",
                        MyWarSupport = myWs,
                        TheirWarSupportKnown = true,
                        TheirWarSupport = theirWs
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
