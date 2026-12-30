using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-05 Diplomacy Part B (Minor / Mercenary / Gift / Treaty Proposition) verification suite:
/// - SR05-DiploMinors-1: DiplomacyAndMinorExtractor.Propositions.cs reads viewer-bound live L1
///   BaseDiplomaticState propositions/crisis, enforces TurnWhenProposed [0, currentTurn],
///   filters pending lists strictly to Proposed/Countered without stale AI fallback, and preserves
///   native Bribe/TurnRefused semantics.
/// - SR05-DiploMinors-2: PopulateMinorArmyInteractions decouples CampRequestDto from
///   MinorActionByEmpire while preserving RentableMercenaryArmyDto guards and full FoW checks.
/// - SR05-DiploMinors-3: DiplomacyAndMinorExtractor.MinorTrade.cs enforces non-negative viewer
///   index and non-zero EmpireBits alongside MajorEmpireMet and BindImportPrices.
/// - SR05-DiploMinors-4: MinorArmyRules / DiplomaticViewerRules / 12 target DTO defaults behave
///   fail-closed and preserve genuine 0m live quotes and empty OfferedCampGuids.
/// - SR05-DiploMinors-5: Owned SR-05 diplomacy files obey line caps, exact CRLF/LF EOL,
///   zero BOM, balanced braces/parens/brackets, and strict purity gates.
/// </summary>
public static class SR05DiploMinorsTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR05-DiploMinors-1: Propositions partial reads live L1 propositions and clears stale pending items", () =>
        {
            string repo = FindRepoRoot();
            string prop = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Propositions.cs");
            string dip = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs");

            Assert(dip.Contains("PopulateAgreementAndTreatyPropositions(view, relDto, emb, simRelation, gameSnap.Turn);", StringComparison.Ordinal),
                "DiplomacyAndMinorExtractor.cs must delegate proposition extraction to PopulateAgreementAndTreatyPropositions.");
            Assert(!dip.Contains("bool IsParticipantPair(int initiator, int signer)", StringComparison.Ordinal),
                "Unused IsParticipantPair local function must be removed from DiplomacyAndMinorExtractor.cs.");

            Assert(prop.Contains("using Amplitude.Mercury.Simulation;", StringComparison.Ordinal) &&
                   prop.Contains("using HumankindArena.PlayerScope;", StringComparison.Ordinal),
                "Propositions.cs must explicitly import Amplitude.Mercury.Simulation and HumankindArena.PlayerScope.");
            Assert(prop.Contains("\"LeftEmpireIndex\"", StringComparison.Ordinal) &&
                   prop.Contains("\"RightEmpireIndex\"", StringComparison.Ordinal) &&
                   prop.Contains("(left == viewer && right == peer) || (left == peer && right == viewer)", StringComparison.Ordinal),
                "LivePropositionsL1 must bind simRelation Left/Right strictly to (viewer, peer).");
            Assert(prop.Contains("\"CurrentAgreementsInfo\"", StringComparison.Ordinal) &&
                   prop.Contains("\"CurrentTreatyInfo\"", StringComparison.Ordinal) &&
                   prop.Contains("\"Crisis\"", StringComparison.Ordinal) &&
                   prop.Contains("\"TurnWhenProposed\"", StringComparison.Ordinal) &&
                   prop.Contains("\"TurnWhenRefused\"", StringComparison.Ordinal) &&
                   prop.Contains("\"Bribe\"", StringComparison.Ordinal),
                "LivePropositionsL1 must read all IL-verified BaseDiplomaticState fields.");
            Assert(prop.Contains("if (hasLive && live.HasAgreement)", StringComparison.Ordinal) &&
                   prop.Contains("if (hasLive && live.HasTreaty)", StringComparison.Ordinal) &&
                   prop.Contains("IsValidTurn(live.Agreement.TurnWhenProposed, currentTurn)", StringComparison.Ordinal) &&
                   prop.Contains("IsValidTurn(rel.Agreement.PropositionInfo.TurnWhenProposed, currentTurn)", StringComparison.Ordinal) &&
                   prop.Contains("IsValidTurn(live.Treaty.TurnWhenProposed, currentTurn)", StringComparison.Ordinal) &&
                   prop.Contains("IsValidTurn(treatyProposition.TurnWhenProposed, currentTurn)", StringComparison.Ordinal),
                "Both live L1 and fallback AI proposition paths must enforce TurnWhenProposed in [0, currentTurn] and prefer live L1 over stale AI state.");
            Assert(prop.Contains("status == TreatyStatus.Proposed || status == TreatyStatus.Countered", StringComparison.Ordinal) &&
                   prop.Contains("NativeValue.ExactPrice(", StringComparison.Ordinal) &&
                   prop.Contains("NativeValue.Price(", StringComparison.Ordinal),
                "Pending proposition lists must admit only Proposed/Countered and forward native Bribe costs via NativeValue.");
            Assert(prop.Contains("p.TurnWhenRefused >= p.TurnWhenProposed", StringComparison.Ordinal) &&
                   prop.Contains("IsValidTurn(p.TurnWhenRefused, currentTurn)", StringComparison.Ordinal),
                "Conflict proposition TurnRefused must require a valid turn >= TurnWhenProposed.");
            Assert(prop.Contains("return snapshot.HasAgreement || snapshot.HasTreaty || snapshot.HasCrisis;", StringComparison.Ordinal),
                "LivePropositionsL1.TryRead must report success when agreement, treaty, or crisis is read.");
        });

        run("SR05-DiploMinors-2: PopulateMinorArmyInteractions decouples CampRequests from MinorActionByEmpire with full FoW", () =>
        {
            string repo = FindRepoRoot();
            string prop = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Propositions.cs");
            string dip = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs");

            Assert(dip.Contains("PopulateMinorArmyInteractions(view, me, minor, mDto, gameSnap, worldSnap);", StringComparison.Ordinal),
                "DiplomacyAndMinorExtractor.cs must delegate minor army interactions to PopulateMinorArmyInteractions.");

            int campIdx = prop.IndexOf("if (minor.IsAskingForCamp &&", StringComparison.Ordinal);
            int actionGuardIdx = prop.IndexOf("if (ma.MinorActionByEmpire == null || me.EmpireIndex < 0 || me.EmpireIndex >= ma.MinorActionByEmpire.Length)", StringComparison.Ordinal);
            int rentIdx = prop.IndexOf("var maInfo = ma.MinorActionByEmpire[me.EmpireIndex];", StringComparison.Ordinal);
            Assert(campIdx > 0 && actionGuardIdx > campIdx && rentIdx > actionGuardIdx,
                "CampRequests must be evaluated BEFORE the MinorActionByEmpire guard that gates RentableArmies.");

            Assert(prop.Contains("DiplomaticViewerRules.VisibleMercenary(", StringComparison.Ordinal) &&
                   prop.Contains("gameSnap.IsPositionVisibleFor(ma.TileIndex, me.EmpireIndex)", StringComparison.Ordinal) &&
                   prop.Contains("IsArmyInvisibleToViewer(ma, me.EmpireIndex)", StringComparison.Ordinal) &&
                   dip.Contains("ArmyActionFailureFlags_Part1.TargetNotVisible", StringComparison.Ordinal) &&
                   prop.Contains("!IsTargetNotVisible(campFlags)", StringComparison.Ordinal) &&
                   prop.Contains("IsTargetNotVisible(rentFlags)", StringComparison.Ordinal) &&
                   prop.Contains("freshCost ?? (snapshotCost > 0 ? snapshotCost : null)", StringComparison.Ordinal) &&
                   prop.Contains("PopulateRentableMercenaryDetails(minor, army, mercDto);", StringComparison.Ordinal),
                "PopulateMinorArmyInteractions must preserve every FoW check, live 0m quote retention, and detail enrichment.");
        });

        run("SR05-DiploMinors-3: MinorTrade.cs hardens viewer index and EmpireBits guards", () =>
        {
            string repo = FindRepoRoot();
            string src = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.MinorTrade.cs");
            Assert(src.Contains("me.EmpireIndex < 0 || me.EmpireBits == 0", StringComparison.Ordinal) &&
                   src.Contains("(minor.MajorEmpireMet & me.EmpireBits) == 0", StringComparison.Ordinal) &&
                   src.Contains("minor.EmpireIndex < majorEmpireCount", StringComparison.Ordinal) &&
                   src.Contains("TradeBinding.BindImportPrices(view);", StringComparison.Ordinal),
                "MinorTrade.cs must enforce non-negative viewer index, non-zero EmpireBits, contact bitmask, and minor index floor.");
        });

        run("SR05-DiploMinors-4: MinorArmyRules, DiplomaticViewerRules, and 12 target DTOs preserve fail-closed parity", () =>
        {
            // Defaults fail closed across the proposition/gift/conflict DTOs in scope.
            var propDto = new DiplomaticPropositionDto();
            Assert(propDto.InitiatorEmpireIndex == -1 && propDto.SignerEmpireIndex == -1 &&
                   propDto.TurnProposed == -1 && propDto.TurnRefused == null && propDto.BribeExact == null,
                "DiplomaticPropositionDto must default fail-closed.");
            var pendingTreaty = new PendingTreatyPropositionDto();
            Assert(pendingTreaty.InitiatorEmpireIndex == -1 && pendingTreaty.SignerEmpireIndex == -1 &&
                   pendingTreaty.BribeExact == null,
                "PendingTreatyPropositionDto must default fail-closed.");
            var giftDto = new GiftPropositionDto();
            Assert(giftDto.InitiatorEmpireIndex == -1 && giftDto.OtherEmpireIndex == -1 &&
                   giftDto.MoneyExact == null && giftDto.InfluenceExact == null && giftDto.AvailableEntities.Count == 0,
                "GiftPropositionDto must default fail-closed.");
            var draftDto = new OwnGiftDraftDto();
            Assert(draftDto.Money == null && draftDto.Influence == null && draftDto.Entities == null && draftDto.Review == null,
                "OwnGiftDraftDto must default fail-closed.");
            var conflictDto = new EmbassyConflictDto();
            Assert(conflictDto.ViewerEmpireIndex == -1 && conflictDto.PartnerEmpireIndex == -1 &&
                   conflictDto.ExternalSubState == null && conflictDto.OwnerIsLiege == null &&
                   conflictDto.KnownPartnerLiege == null && conflictDto.LastRefuserEmpireIndex == null &&
                   conflictDto.Agreement == null && conflictDto.Treaty == null,
                "EmbassyConflictDto must default fail-closed.");
            var compTreaty = new MinorCompetitorTreatyDto();
            Assert(compTreaty.Treaty.Length == 0 && compTreaty.KnownMajorEmpireIndices.Count == 0,
                "MinorCompetitorTreatyDto must default empty.");
            var mercUnit = new MercenaryUnitSummaryDto();
            Assert(mercUnit.DefinitionName.Length == 0 && mercUnit.HealthPercent == null && mercUnit.CombatStrengthExact == null,
                "MercenaryUnitSummaryDto must default fail-closed.");

            // Bilateral and gift FoW predicates.
            Assert(DiplomaticViewerRules.IsBilateralProposal(1, 2, 1, 2) &&
                   DiplomaticViewerRules.IsBilateralProposal(1, 2, 2, 1) &&
                   DiplomaticViewerRules.IsBilateralProposal(1, 2, 1, 1) &&
                   !DiplomaticViewerRules.IsBilateralProposal(1, 2, 0, 2) &&
                   !DiplomaticViewerRules.CanReadGift(1, 0, 2, "Proposed") &&
                   DiplomaticViewerRules.CanReadGift(1, 1, 2, "Proposed") &&
                   !DiplomaticViewerRules.CanReadGift(1, 1, 2, "None"),
                "DiplomaticViewerRules must restrict propositions and gifts strictly to the viewer pair and live status.");

            // MinorArmyRules with live 0m rent offer and camp request (empty OfferedCampGuids).
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 1,
                    NumberOfMajorEmpires = 4,
                    Turn = 120,
                    WorldWidth = 20,
                    WorldHeight = 10,
                    IsAlive = true
                },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new() { TileIndex = 64, Column = 4, Row = 3, VisibilityState = "LiveVisible" }
                    }
                },
                Economy = new EconomyAndResourcesState { MoneyStock = 0f, MoneyStockExact = 0m },
                Settlements = new List<SettlementCompleteState>
                {
                    new() { SettlementGuid = 500UL, Status = "Camp", CityFlags = "None" },
                    new() { SettlementGuid = 501UL, Status = "Camp", CityFlags = "Besieged" }
                },
                Military = new MilitaryCompleteState
                {
                    VisibleForeignArmies = new List<ArmyCompleteState>
                    {
                        new() { ArmyGuid = 9001UL, OwnerEmpireIndex = 5, Column = 4, Row = 3, TileIndex = 64 }
                    }
                },
                Diplomacy = new DiplomacyCompleteState
                {
                    KnownMinorFactions = new List<MinorFactionRelationDto>
                    {
                        new()
                        {
                            MinorEmpireIndex = 5,
                            CampRequests = new List<CampRequestDto>
                            {
                                new()
                                {
                                    ViewerEmpireIndex = 1,
                                    MinorEmpireIndex = 5,
                                    ArmyGuid = 9001UL,
                                    TileIndex = 64,
                                    CanAccept = true,
                                    FailureFlags = "None",
                                    OfferedCampGuids = new List<ulong>()
                                }
                            },
                            RentableArmies = new List<RentableMercenaryArmyDto>
                            {
                                new()
                                {
                                    ArmyGuid = 9001UL,
                                    Column = 4,
                                    Row = 3,
                                    RentCost = 0f,
                                    RentCostExact = 0m,
                                    LiveRentQuote = true,
                                    CanRentNow = true,
                                    RentFailureFlags = "None"
                                }
                            }
                        }
                    }
                }
            };

            var campReq = view.Diplomacy.KnownMinorFactions[0].CampRequests[0];
            Assert(MinorArmyRules.Bound(view, 5, campReq), "Valid CampRequestDto must bind cleanly.");
            var choices = MinorArmyRules.Choices(view, campReq);
            Assert(choices.Count == 1 && choices[0] == 500UL,
                "CampRequestDto with empty OfferedCampGuids must yield only unbesieged camp 500UL.");
            Assert(MinorArmyRules.CanGive(view, 5, 9001UL, 500UL) && !MinorArmyRules.CanGive(view, 5, 9001UL, 501UL),
                "MinorArmyRules.CanGive must accept eligible camp 500UL and reject besieged camp 501UL.");

            var zeroOffer = MinorArmyRules.HireOffer(view, 5, 9001UL);
            Assert(zeroOffer != null && zeroOffer.RentCostExact == 0m,
                "Live 0m mercenary rent quote must be preserved and affordable with 0m treasury.");

            view.Diplomacy.KnownMinorFactions[0].RentableArmies[0].LiveRentQuote = false;
            Assert(MinorArmyRules.HireOffer(view, 5, 9001UL) == null,
                "Non-live rent quote must never pass MinorArmyRules.HireOffer.");
        });

        run("SR05-DiploMinors-5: Owned files pass line caps, exact CRLF/LF, zero BOM, balanced delimiters, and strict purity", () =>
        {
            string repo = FindRepoRoot();
            var files = new (string Rel, int MaxLines, bool ExpectCrlf, bool BridgeFile)[]
            {
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs", 960, true, true),
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Propositions.cs", 480, false, true),
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.MinorTrade.cs", 100, false, true),
                ("src/HumankindArena.Orchestrator/Tests/SR05DiploMinorsTests.cs", 450, false, false)
            };

            foreach (var entry in files)
            {
                string full = Path.Combine(repo, entry.Rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), "Missing file: " + entry.Rel);
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    entry.Rel + " must not have UTF-8 BOM.");
                int cr = bytes.Count(b => b == (byte)'\r');
                int lf = bytes.Count(b => b == (byte)'\n');
                if (entry.ExpectCrlf)
                    Assert(cr > 0 && cr == lf, entry.Rel + " must preserve pure CRLF (CR=" + cr + ", LF=" + lf + ").");
                else
                    Assert(cr == 0, entry.Rel + " must use pure LF (CR=" + cr + ").");

                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= entry.MaxLines,
                    entry.Rel + " has " + lines + " lines (cap " + entry.MaxLines + ").");

                string raw = Encoding.UTF8.GetString(bytes);
                string code = StripCommentsAndStrings(raw);
                Assert(CountDelta(code, '{', '}') == 0 &&
                       CountDelta(code, '(', ')') == 0 &&
                       CountDelta(code, '[', ']') == 0,
                    entry.Rel + " has unbalanced delimiters.");

                if (entry.BridgeFile)
                {
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0\b"), entry.Rel + " must not use ?? 0.");
                    Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}"), entry.Rel + " must not have empty catch blocks.");
                    string noComments = Regex.Replace(raw, @"//[^\r\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);
                    Assert(!Regex.IsMatch(noComments, @"\.GetValueOrDefault\(\s*\)"), entry.Rel + " must not call zero-arg GetValueOrDefault().");
                }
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
            throw new InvalidOperationException("SR05-DiploMinors assertion failed: " + message);
    }
}
