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
/// SR-08 Diplomacy Part B (Minor RentArmyPatronageBonusExact &amp; GiftCandidates audit):
/// - SR08-DiploMinors-1: DiplomacyAndMinorExtractor.Minors.cs preserves combined AllowInvestment +
///   TradeResources/RentArmy permission gating (aligned with SR03:3130-3135, 3204-3209 &amp; SR07:7424-7493, 7729-7741)
///   and maps all 9 MinorActiveTreatyYieldsDto fields cleanly.
/// - SR08-DiploMinors-2: GiftCandidates.cs maps all 10 live GiftPropositionDto fields and all 7
///   OwnGiftDraftDto fields, preserves BothEliminated/PartialyEliminated/Eliminated filtering, keeps
///   private slot/limit fields unset, and guards null Settlements/OwnArmies while keeping lingering drafts cancellable.
/// - SR08-DiploMinors-3: GiftBinding &amp; GiftOfferRules runtime checks on empty-entity posted gifts,
///   cancel-only own drafts, exact-amount consistency, and eliminated peers.
/// - SR08-DiploMinors-4: Hygiene invariants on Minors.cs, GiftCandidates.cs, and SR08DiploMinorsTests.cs.
/// </summary>
public static class SR08DiploMinorsTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR08-DiploMinors-1: Minors.cs gates Trade/Rent patronage bonuses on combined IL-verified permissions", () =>
        {
            string repo = FindRepoRoot();
            string raw = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Minors.cs");
            string code = StripCommentsAndStrings(raw);

            Assert(raw.Contains("SR03:3130-3135, 3204-3209", StringComparison.Ordinal) &&
                   raw.Contains("SR07:7424-7493, 7729-7741", StringComparison.Ordinal),
                "Minors.cs must document the exact AllowInvestment (32) + TradeResources (1) / RentArmy (2) IL split.");
            Assert(code.Contains("MinorPermission.AllowInvestment") &&
                   code.Contains("MinorPermission.TradeResources") &&
                   code.Contains("MinorPermission.RentArmy"),
                "Minors.cs must retain AllowInvestment, TradeResources, and RentArmy permission checks.");

            foreach (string field in new[]
            {
                "MoneyGainForMajorExact",
                "ResearchGainForMajorExact",
                "InfluenceGainForMajorExact",
                "TradeCostMultiplierExact",
                "RentCostMultiplierExact",
                "IdeologicalAxisModifierNetExact",
                "AgentPatronageBonusExact",
                "TradingPatronageBonusExact",
                "RentArmyPatronageBonusExact"
            })
            {
                Assert(code.Contains(field + " ="),
                    "Minors.cs must populate MinorActiveTreatyYieldsDto." + field + ".");
            }
        });

        run("SR08-DiploMinors-2: GiftCandidates.cs maps GiftPropositionDto(10)/OwnGiftDraftDto(7) and guards BothEliminated/null lists", () =>
        {
            string repo = FindRepoRoot();
            string raw = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/GiftCandidates.cs");
            string code = StripCommentsAndStrings(raw);

            Assert(raw.Contains("\"BothEliminated\"", StringComparison.Ordinal) &&
                   raw.Contains("\"PartialyEliminated\"", StringComparison.Ordinal) &&
                   raw.Contains("\"Eliminated\"", StringComparison.Ordinal) &&
                   raw.Contains("IsEliminatedGiftState(relation.DiplomaticState)", StringComparison.Ordinal),
                "GiftCandidates.cs must filter PartialyEliminated, BothEliminated, and Eliminated consistently in both FillCurrentGift and FillGiftCandidates.");
            Assert(code.Contains("if (view.Settlements != null)") &&
                   code.Contains("if (view.Military?.OwnArmies != null)"),
                "FillGiftCandidates must guard null Settlements and OwnArmies collections.");

            int draftIdx = code.IndexOf("TryGetOwnGiftDraft", StringComparison.Ordinal);
            int elimIdx = code.IndexOf("if (relation.OtherIsAlive!=true || IsEliminatedGiftState(relation.DiplomaticState))return;", StringComparison.Ordinal);
            int candIdx = code.IndexOf("if (view.Settlements != null)", StringComparison.Ordinal);
            Assert(draftIdx > 0 && elimIdx > draftIdx && candIdx > elimIdx,
                "FillGiftCandidates must expose any lingering own draft for cancellation before skipping candidate lookup on eliminated peers.");

            Assert(!code.Contains("GiftPropositionIndex=") && !code.Contains("MoneyMax=") && !code.Contains("InfluenceMax="),
                "GiftCandidates.cs must keep private slot/limit fields unset.");
            Assert(code.Contains("GiftBinding.PublishedSlot(viewer,peer,slot,gift.PoolAllocationIndex") &&
                   code.Contains("GiftBinding.Posted(view.Meta,posted)"),
                "GiftCandidates.cs must enforce bilateral PublishedSlot and Posted envelope validation.");
        });

        run("SR08-DiploMinors-3: GiftBinding and GiftOfferRules validate empty-entity gifts, cancel-only drafts, and eliminated peers", () =>
        {
            var meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                EmpireIndex = 1,
                NumberOfMajorEmpires = 4,
                Turn = 296,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 1, IsSelf = true },
                    new() { EmpireIndex = 2, IsSelf = false }
                }
            };
            var emptyGift = new GiftPropositionDto
            {
                Review = new string('A', 64),
                InitiatorEmpireIndex = 2,
                OtherEmpireIndex = 1,
                IsInitiator = false,
                Status = "Proposed",
                ProposedAtTurn = 295,
                MoneyExact = 0m,
                MoneyCurrent = 0f,
                InfluenceExact = 0m,
                InfluenceCurrent = 0f,
                AvailableEntities = new List<GiftEntityOptionDto>()
            };
            Assert(GiftBinding.Posted(meta, emptyGift) && !GiftBinding.HasContents(emptyGift) && !GiftBinding.CanAccept(emptyGift),
                "Empty posted gift (post-CheckGiftPropositionAgainstEntityChanges) must stay visible for RefuseGift but fail CanAccept.");

            emptyGift.MoneyExact = 50m;
            emptyGift.MoneyCurrent = 50f;
            Assert(GiftBinding.Posted(meta, emptyGift) && GiftBinding.HasContents(emptyGift) && GiftBinding.CanAccept(emptyGift),
                "Posted gift with 50m Money must satisfy HasContents and CanAccept.");

            var view = new EmpireCompleteHumanView
            {
                Meta = meta,
                Settlements = new List<SettlementCompleteState>(),
                Military = new MilitaryCompleteState { OwnArmies = new List<ArmyCompleteState>() },
                Diplomacy = new DiplomacyCompleteState()
            };
            var rel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherIsAlive = false,
                DiplomaticState = "BothEliminated",
                GiftDraft = new OwnGiftDraftDto
                {
                    Sender = 1,
                    Recipient = 2,
                    Money = null,
                    Influence = null,
                    CancelOnly = true,
                    Entities = new List<ulong>(),
                    Review = new string('B', 64)
                }
            };
            Assert(GiftOfferRules.CanReview(view, rel) && !GiftOfferRules.CanEdit(view, rel) && !GiftOfferRules.CanStart(view, rel),
                "Cancel-only lingering draft must remain reviewable for cancel while blocking edits/new drafts on eliminated peer.");
        });

        run("SR08-DiploMinors-4: Owned SR-08 diplomacy files satisfy line caps, pure LF, zero BOM, balanced delimiters, and strict purity", () =>
        {
            string repo = FindRepoRoot();
            var files = new (string Rel, int MaxLines, bool BridgeFile)[]
            {
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Minors.cs", 970, true),
                ("src/HumankindLLMBridge/Extractors/GiftCandidates.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tests/SR08DiploMinorsTests.cs", 300, false)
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

                if (entry.BridgeFile)
                {
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0\b"), entry.Rel + " must not use ?? 0.");
                    Assert(!Regex.IsMatch(code, @"(?<![=!<>])=\s*-1\b"), entry.Rel + " must not use = -1.");
                    Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}"), entry.Rel + " must not contain empty catch.");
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
            throw new InvalidOperationException("SR08-DiploMinors assertion failed: " + message);
    }
}
