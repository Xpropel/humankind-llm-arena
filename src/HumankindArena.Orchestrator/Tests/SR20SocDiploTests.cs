using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-20 Diplomacy semantic fallback &amp; rent-failure prose suite (SF-05, SF-06, #475):
    /// - SR20-SocDiplo-1 (SF-05): SignTreaty(EndRebellion) rejects ActiveAgreements drift, Peace->War, third-party liege changes, and Conflict crisis closure without a Signed EndRebellion treaty, while accepting explicit Signed EndRebellion receipts and legacy Conflict-null war-end-to-vassal restoration.
    /// - SR20-SocDiplo-2 (SF-06): ProposeInternationalCrisisCompliance rejects bare peer demand count drops when MustAnswerEnforcedDemand is null or unchanged, while accepting true->false enforced demand clearance and CrisisClosed.
    /// - SR20-SocDiplo-3 (#475): FormatRentableMercenaryArmyStatus expands IsRented, SameEmpire, TargetOwnerNotMinorEmpire, and TrespassingStatus into prose on the legacy non-live-quote fallback without overriding LiveRentQuote or unknown eligibility.
    /// - SR20-SocDiplo-4: Line-cap, pure-LF, zero-BOM, secret-free, and strict-gate purity checks across SR-20 owned files.
    /// </summary>
    public static class SR20SocDiploTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR20-SocDiplo-1: SF-05 RebellionClosed rejects unrelated agreement/state/liege drift and unverified crisis close while keeping real EndRebellion receipts", () =>
            {
                var baseBefore = MakeRebView(500, pendingTreaty: true, state: "War", isAtWar: true, vassalRestored: false);
                string review = BilateralOrderRules.Reply(1, baseBefore.Diplomacy.MajorRelations[0], "SignTreaty");
                var cmd = new GameActionCommandDto
                {
                    ActionId = "sr20-reb",
                    ActionType = "diplomatic_action",
                    Parameters = new Dictionary<string, string>
                    {
                        ["otherEmpireIndex"] = "2",
                        ["action"] = "SignTreaty",
                        ["review"] = review
                    }
                };
                var ticket = MakeTicket(cmd, "OrderDiplomaticAction");
                OrderOutcomeKind Eval(EmpireCompleteHumanView b, EmpireCompleteHumanView a) =>
                    SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, b, a).Outcome;

                // Positive A: Explicit Signed EndRebellion treaty receipt with Conflict present
                Assert(Eval(
                    MakeRebView(500, true, "War", true, false, crisisStatus: "OnGoing"),
                    MakeRebView(501, false, "War", true, false, crisisStatus: "None", treatyStatus: "Signed")) == OrderOutcomeKind.Applied,
                    "Explicit Signed EndRebellion treaty receipt must verify Applied.");

                // Positive B: Legacy Conflict-null snapshot with war ended and peer restored as vassal
                Assert(Eval(
                    baseBefore,
                    MakeRebView(501, false, "VassalToLiege", false, true)) == OrderOutcomeKind.Applied,
                    "Legacy Conflict-null war-end-to-vassal transition must verify Applied.");

                // Negative 1: ActiveAgreements drift alone (Conflict null)
                var agrDrift = MakeRebView(501, false, "War", true, false);
                agrDrift.Diplomacy.MajorRelations[0].ActiveAgreements = "OpenBorders";
                Assert(Eval(baseBefore, agrDrift) == OrderOutcomeKind.PendingOrUnverified,
                    "Bare ActiveAgreements drift must NOT confirm EndRebellion.");

                // Negative 2: DiplomaticState Peace -> War drift
                var peaceBefore = MakeRebView(500, true, "Peace", false, false);
                var warAfter = MakeRebView(501, false, "War", true, false);
                Assert(Eval(peaceBefore, warAfter) == OrderOutcomeKind.PendingOrUnverified,
                    "DiplomaticState Peace->War drift must NOT confirm EndRebellion.");

                // Negative 3: Third-party LiegeEmpireIndex change (E3, not peer E2)
                var liegeDrift = MakeRebView(501, false, "War", true, false);
                liegeDrift.Diplomacy.LiegeEmpireIndex = 3;
                Assert(Eval(baseBefore, liegeDrift) == OrderOutcomeKind.PendingOrUnverified,
                    "Unrelated third-party LiegeEmpireIndex change must NOT confirm EndRebellion.");

                // Negative 4: Conflict present and CrisisStatus closed without Signed EndRebellion treaty
                Assert(Eval(
                    MakeRebView(500, true, "War", true, false, crisisStatus: "OnGoing"),
                    MakeRebView(501, false, "Peace", false, true, crisisStatus: "None", treatyStatus: null)) == OrderOutcomeKind.PendingOrUnverified,
                    "Conflict-backed closure without Signed EndRebellion treaty must stay PendingOrUnverified.");

                // Negative 5: Conflict present with ActiveAgreements drift only
                var conflictAgrDrift = MakeRebView(501, false, "War", true, false, crisisStatus: "OnGoing");
                conflictAgrDrift.Diplomacy.MajorRelations[0].ActiveAgreements = "NonAggression";
                Assert(Eval(
                    MakeRebView(500, true, "War", true, false, crisisStatus: "OnGoing"),
                    conflictAgrDrift) == OrderOutcomeKind.PendingOrUnverified,
                    "Conflict-backed ActiveAgreements drift must stay PendingOrUnverified.");
            });

            run("SR20-SocDiplo-2: SF-06 ProposeInternationalCrisisCompliance rejects bare demand count drops while keeping enforced clearance and CrisisClosed", () =>
            {
                var cmd = new GameActionCommandDto
                {
                    ActionId = "sr20-crisis",
                    ActionType = "diplomatic_action",
                    Parameters = new Dictionary<string, string>
                    {
                        ["action"] = "ProposeInternationalCrisisCompliance",
                        ["otherEmpireIndex"] = "2"
                    }
                };
                var ticket = MakeTicket(cmd, "OrderDiplomaticAction");
                OrderOutcomeKind Eval(EmpireCompleteHumanView b, EmpireCompleteHumanView a) =>
                    SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, b, a).Outcome;

                // Negative 1: Bare demand count drop (2 -> 0) with unknown MustAnswerEnforcedDemand
                Assert(Eval(
                    MakeCrisisView(500, "InternationalCrisisVoteInProgress", null, 2),
                    MakeCrisisView(505, "InternationalCrisisVoteEnded", null, 0)) == OrderOutcomeKind.PendingOrUnverified,
                    "Bare peer demand drop (2->0) with null MustAnswerEnforcedDemand must stay PendingOrUnverified.");

                // Negative 2: Partial demand drop (2 -> 1) with MustAnswerEnforcedDemand false -> false
                Assert(Eval(
                    MakeCrisisView(500, "InternationalCrisisVoteInProgress", false, 2),
                    MakeCrisisView(505, "InternationalCrisisVoteEnded", false, 1)) == OrderOutcomeKind.PendingOrUnverified,
                    "Partial demand drop (2->1) without enforced clearance must stay PendingOrUnverified.");

                // Negative 3: MustAnswerEnforcedDemand still true
                Assert(Eval(
                    MakeCrisisView(500, "InternationalCrisisVoteInProgress", true, 2),
                    MakeCrisisView(505, "InternationalCrisisVoteEnded", true, 0)) == OrderOutcomeKind.PendingOrUnverified,
                    "Enforced demand remaining true must stay PendingOrUnverified.");

                // Negative 4: Already ended in before
                Assert(Eval(
                    MakeCrisisView(500, "InternationalCrisisVoteEnded", true, 1),
                    MakeCrisisView(505, "InternationalCrisisVoteEnded", false, 0)) == OrderOutcomeKind.PendingOrUnverified,
                    "Already-ended vote status must not confirm compliance.");

                // Positive A: Enforced demand cleared (true -> false)
                Assert(Eval(
                    MakeCrisisView(500, "OnGoing", true, 0),
                    MakeCrisisView(505, "InternationalCrisisVoteEnded", false, 0)) == OrderOutcomeKind.Applied,
                    "MustAnswerEnforcedDemand true->false with VoteEnded must verify Applied.");

                // Positive B: CrisisClosed -> None
                Assert(Eval(
                    MakeCrisisView(500, "InternationalCrisisVoteInProgress", false, 1),
                    MakeCrisisView(505, "None", false, 0)) == OrderOutcomeKind.Applied,
                    "CrisisClosed (Status->None) must verify Applied.");
            });

            run("SR20-SocDiplo-3: FormatRentableMercenaryArmyStatus expands IsRented, SameEmpire, TargetOwnerNotMinorEmpire, and TrespassingStatus prose", () =>
            {
                var view = MakeBaseView(frame: 300);
                var minor = new MinorFactionRelationDto
                {
                    MinorEmpireIndex = 12,
                    Name = "Free Folk",
                    Status = "Zenith",
                    CurrentPermission = "RentArmy"
                };
                var legacyBlocked = new RentableMercenaryArmyDto
                {
                    ArmyGuid = 777UL,
                    CanRentNow = false,
                    LiveRentQuote = null,
                    RentCostExact = 100m,
                    RentFailureFlags = "IsRented, SameEmpire, TargetOwnerNotMinorEmpire, TrespassingStatus"
                };
                string text = EnginePanelInspector.FormatRentableMercenaryArmyStatus(view, minor, legacyBlocked);
                Assert(text.Contains("IsRented (army is already rented as a mercenary)", StringComparison.Ordinal) &&
                       text.Contains("SameEmpire (army belongs to or is already lent by your empire)", StringComparison.Ordinal) &&
                       text.Contains("TargetOwnerNotMinorEmpire (owner is not an independent minor empire)", StringComparison.Ordinal) &&
                       text.Contains("TrespassingStatus (army is currently trespassing)", StringComparison.Ordinal),
                    $"Missing rent-failure prose expansions:\n{text}");

                var liveBlocked = new RentableMercenaryArmyDto
                {
                    ArmyGuid = 778UL,
                    CanRentNow = false,
                    LiveRentQuote = false,
                    RentFailureFlags = "IsRented"
                };
                string liveText = EnginePanelInspector.FormatRentableMercenaryArmyStatus(view, minor, liveBlocked);
                Assert(liveText == "Unavailable (flags=IsRented, live quote=False)",
                    $"LiveRentQuote=false path must stay fail-closed:\n{liveText}");

                var unknown = new RentableMercenaryArmyDto { ArmyGuid = 779UL, CanRentNow = null, LiveRentQuote = null };
                Assert(EnginePanelInspector.FormatRentableMercenaryArmyStatus(view, minor, unknown) == "Current rental eligibility unknown",
                    "Null CanRentNow must stay unknown.");
            });

            (EmpireCompleteHumanView V,MinorFactionRelationDto M,RentableMercenaryArmyDto R) Charter()
            {
                var view=MakeBaseView(101);
                var meta=view.Meta;meta.SeatObservationSequence=2;meta.CapturedAtUtc=DateTimeOffset.UtcNow;
                meta.WorldHeight=3;meta.WorldWidth=6;meta.WorldSeed=null;
                var m=new MinorFactionRelationDto{MinorEmpireIndex=4,CurrentPermission="TradeResources",
                    EnactedTreatiesKnown=true,LiveTreatyQuotes=true,EnactedTreaties=new(){"OpenContact"},
                    EnactTreatyFailures=new(){"MercenaryCharter=None"}};
                var army=new RentableMercenaryArmyDto{ArmyGuid=444,Column=2,Row=1,LiveRentQuote=true,
                    RentFailureFlags="ActionLocked, IsDefenderArmy | None",IsDefenderArmy=true,CanRentNow=false};
                m.RentableArmies.Add(army);
                view.Diplomacy.KnownMinorFactions.Add(m);
                view.Military=new();
                view.Map=new(){HexTilesIncluded=true};
                view.Map.ExploredHexTiles.Add(new(){Column=2,Row=1,TileIndex=8,VisibilityState="LiveVisible",VisibleArmyGuid=444});
                view.Military.VisibleForeignArmies.Add(new(){Column=2,Row=1,TileIndex=8,OwnerEmpireIndex=4,ArmyGuid=444});
                return (view,m,army);
            }
            run("SR37 mercenary charter separates treaty permission from the live defender restriction",()=>{
                var (v,m,a)=Charter();
                string Render()=>EnginePanelInspector.FormatRentableMercenaryArmyStatus(v,m,a);
                Assert(Render().Contains("RentArmy absent.") && Render().Contains("separate defender restriction") &&
                    !Render().Contains("READY"),"before payment");
                m.CurrentPermission+=", RentArmy";m.EnactedTreaties.Add("MercenaryCharter");
                a.RentFailureFlags="IsDefenderArmy | None";
                Assert(Render().Contains("RentArmy granted. This defender is still blocked") &&
                    !Render().Contains("RentArmy absent.") && !Render().Contains("READY"),"after payment");
            });
            run("SR37 mercenary charter suppresses the extra warning on weak, mixed or stale evidence",()=>{
                for(int i=0;i<13;i++){
                    var (v,m,a)=Charter();
                    switch(i){
                        case 0:m.LiveTreatyQuotes=false;break;
                        case 1:m.EnactedTreatiesKnown=false;break;
                        case 2:m.RentableArmies.Add(a);break;
                        case 3:a.LiveRentQuote=false;break;
                        case 4:a.IsDefenderArmy=false;break;
                        case 5:a.RentFailureFlags="ActionLocked, NotIsDefenderArmy";break;
                        case 6:a.CanRentNow=null;break;
                        case 7:m.EnactTreatyFailures.Clear();break;
                        case 8:v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";break;
                        case 9:m.CurrentPermission="RentArmy";break;
                        case 10:v.Meta.IsAlive=false;break;
                        case 11:v.Military.VisibleForeignArmies[0].OwnerEmpireIndex++;break;
                        case 12:v.UnavailableSections.Add("Military");break;
                    }
                    var line=EnginePanelInspector.FormatRentableMercenaryArmyStatus(v,m,a);
                    Assert(!line.Contains("RentArmy absent.") && !line.Contains("RentArmy granted."),"bad reading "+i);
                }
            });

            run("SR20-SocDiplo-4: Owned SR-20 files obey line caps, pure LF, zero BOM, secret-free, and strict purity", () =>
            {
                string repo = FindRepoRoot();
                var files = new (string Rel, int MaxLines)[]
                {
                    ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BilateralEvidence.cs", 1000),
                    ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Minor.cs", 1000),
                    ("src/HumankindArena.Orchestrator/Tests/Round26OrchestratorPlatformAndSecurity20Tests.cs", 1000),
                    ("src/HumankindArena.Orchestrator/Tests/SR20SocDiploTests.cs", 1000)
                };

                var banned = new[]
                {
                    (Name: "null-coalesce-zero", Rx: new Regex(@"\?\?\s*0\b")),
                    (Name: "null-coalesce-max", Rx: new Regex(@"\?\?\s*int\.MaxValue\b")),
                    (Name: "empty-catch", Rx: new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}")),
                    (Name: "zero-arg-gvod", Rx: new Regex(@"\.GetValueOrDefault\(\s*\)")),
                    (Name: "secret-prefix", Rx: new Regex(@"sk-" + "st-"))
                };

                foreach (var (rel, maxLines) in files)
                {
                    string full = Path.Combine(repo, rel.Replace('/', Path.DirectorySeparatorChar));
                    Assert(File.Exists(full), $"Missing file: {rel}");
                    byte[] bytes = File.ReadAllBytes(full);
                    Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                        $"{rel} must have zero UTF-8 BOM.");
                    string text = Utf8NoBom.GetString(bytes);
                    Assert(!text.Contains('\r'), $"{rel} must use pure LF line endings.");
                    string[] lines = text.Split('\n');
                    int lineCount = text.EndsWith("\n", StringComparison.Ordinal) ? lines.Length - 1 : lines.Length;
                    Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines (cap {maxLines}).");

                    foreach (var (name, rx) in banned)
                        Assert(!rx.IsMatch(text), $"{rel} violated strict gate ({name}).");

                    string negAssign = "= " + "-1";
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (lines[i].Contains(negAssign, StringComparison.Ordinal) &&
                            !lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal))
                        {
                            Assert(false, $"{rel}:{i + 1} introduced forbidden literal assignment token.");
                        }
                    }
                }
            });
        }

        private static EmpireCompleteHumanView MakeBaseView(int frame) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 1,
                Turn = 120,
                SandboxFrame = frame,
                GameId = "sr20-g",
                LoadId = "sr20-l",
                BridgeVersion = "0.6.20",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = Enumerable.Range(0, 4).Select(i => new FameStandingDto
                {
                    EmpireIndex = i,
                    IsSelf = i == 1,
                    IsAlive = true,
                    EmpireName = "E" + i,
                    Rank = i + 1
                }).ToList()
            },
            Diplomacy = new DiplomacyCompleteState()
        };

        private static EmpireCompleteHumanView MakeRebView(int frame, bool pendingTreaty, string state, bool isAtWar, bool vassalRestored, string? crisisStatus = null, string? treatyStatus = null)
        {
            var v = MakeBaseView(frame);
            if (vassalRestored) v.Diplomacy.VassalEmpireIndices.Add(2);
            var rel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                DiplomaticState = state,
                OtherIsAlive = true,
                IsAtWar = isAtWar,
                ActiveAgreements = "Skirmish",
                Conflict = crisisStatus != null || treatyStatus != null
                    ? new EmbassyConflictDto
                    {
                        ViewerEmpireIndex = 1,
                        PartnerEmpireIndex = 2,
                        CrisisStatus = crisisStatus ?? "None",
                        Treaty = treatyStatus != null
                            ? new DiplomaticPropositionDto
                            {
                                Category = "EndRebellion",
                                Status = treatyStatus,
                                InitiatorEmpireIndex = 2,
                                SignerEmpireIndex = 1,
                                TurnProposed = 120
                            }
                            : null
                    }
                    : null
            };
            if (pendingTreaty)
            {
                rel.PendingTreatyPropositions.Add(new PendingTreatyPropositionDto
                {
                    TreatyType = "EndRebellion",
                    PropositionStatus = "Proposed",
                    InitiatorEmpireIndex = 2,
                    SignerEmpireIndex = 1,
                    TurnProposed = 120
                });
            }
            v.Diplomacy.MajorRelations.Add(rel);
            return v;
        }

        private static EmpireCompleteHumanView MakeCrisisView(int frame, string status, bool? mustAnswer, int peerDemands)
        {
            var v = MakeBaseView(frame);
            v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                DiplomaticState = "Peace",
                IsAtWar = false,
                Conflict = new EmbassyConflictDto
                {
                    ViewerEmpireIndex = 1,
                    PartnerEmpireIndex = 2,
                    RelationState = "Peace",
                    EffectiveState = "Peace",
                    CrisisStatus = status,
                    MustAnswerEnforcedDemand = mustAnswer
                }
            });
            for (int i = 0; i < peerDemands; i++)
                v.Diplomacy.Demands.Add(new DemandDto { Index = i, InitiatorEmpireIndex = 2, TargetEmpireIndex = 1, Status = "Valid" });
            return v;
        }

        private static GameActionResultDto MakeTicket(GameActionCommandDto cmd, string orderType) => new()
        {
            ActionId = cmd.ActionId,
            ActionType = cmd.ActionType,
            Succeeded = true,
            OrderType = orderType,
            OrderResponse = "Valid",
            PostOrderResponse = "Valid",
            PostOrderResponseValue = 1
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
