using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-08 Society &amp; Diplomacy verification suite (SR-06 live propositions &amp; R14 regression audit):
/// - SR08-SocDiplo-1: SurrenderOrders, SurrenderBalance, SurrenderReadout, and SurrenderWarScoreMath
///   stay 100% pure native under R14 (zero 5m threshold, zero TryComputeBalance, unknown empty flags).
/// - SR08-SocDiplo-2: PendingAgreementProposition and PendingTreatyProposition render TurnProposed,
///   TurnRefused, custom Title, clean Status markdown, avoid E-1/T-1 sentinels, and never mislabel an
///   unverified/unknown treaty row as OUTBOUND.
/// - SR08-SocDiplo-3: CongressPanel omits negative NextSessionTurnBegin (no "on T-1"); SurrenderReadout
///   prints Flags=`unknown` when SubmissionFailureFlags is blank.
/// - SR08-SocDiplo-4: Line caps (incl. MilitaryAndDiplomacyPanels &lt;= 945L CRLF), EOL preservation,
///   zero BOM, balanced delimiters, and strict-gate purity.
/// </summary>
public static class SR08SocDiploTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR08-SocDiplo-1 (R14): Pure native surrender audit across SurrenderOrders, SurrenderBalance, SurrenderReadout, and SurrenderWarScoreMath", () =>
        {
            string root = FindRepoRoot();
            foreach (string rel in new[]
            {
                "src/HumankindLLMBridge/Orders/SurrenderOrders.cs",
                "src/HumankindLLMBridge/Extractors/LiveSurrender.cs",
                "src/PlayerScope/BridgeGuard/SurrenderWarScoreMath.cs",
                "src/PlayerScope/PlayerRules/SurrenderSelection.cs",
                "src/HumankindArena.CliHost/Panels/SurrenderBalance.cs",
                "src/HumankindArena.CliHost/Panels/SurrenderReadout.cs"
            })
            {
                string src = ReadRepo(root, rel);
                Assert(!src.Contains("BetterPropositionMaxSlack", StringComparison.Ordinal) &&
                       !src.Contains("TryComputeBalance", StringComparison.Ordinal) &&
                       !src.Contains("5m", StringComparison.Ordinal) &&
                       !src.Contains("<= 5", StringComparison.Ordinal) &&
                       !src.Contains("> 5", StringComparison.Ordinal),
                    $"{rel} regressed on R14 pure-native surrender (found 5m or TryComputeBalance).");
            }

            Assert(SurrenderBalance.FormatEmpireSeat(0) == "E0" &&
                   SurrenderBalance.FormatEmpireSeat(3) == "E3" &&
                   SurrenderBalance.FormatEmpireSeat(-1) == "unknown" &&
                   SurrenderBalance.FormatAgreementTurnSuffix(356, 357) == ", Proposed=T356, Refused=T357" &&
                   SurrenderBalance.FormatAgreementTurnSuffix(356, null) == ", Proposed=T356" &&
                   SurrenderBalance.FormatAgreementTurnSuffix(-1, -1) == string.Empty,
                "SurrenderBalance seat/turn format helpers must hide negative sentinels cleanly.");
        });

        run("SR08-SocDiplo-2: Diplomacy panel formats PendingAgreement/PendingTreaty turns, titles, clean Status, and avoids E-1/T-1 or false OUTBOUND", () =>
        {
            var view = BuildDiplomacyView(viewer: 0);
            var rel = view.Diplomacy.MajorRelations[0];
            rel.PendingAgreementProposition = new DiplomaticPropositionDto
            {
                Category = "OpenBorders",
                Status = "Refused",
                InitiatorEmpireIndex = 0,
                SignerEmpireIndex = 2,
                TurnProposed = 355,
                TurnRefused = 356
            };
            rel.PendingTreatyPropositions = new List<PendingTreatyPropositionDto>
            {
                new()
                {
                    TreatyType = "Alliance",
                    PropositionStatus = "Proposed",
                    Title = "Grand Accord",
                    InitiatorEmpireIndex = -1,
                    SignerEmpireIndex = -1,
                    TurnProposed = -1
                }
            };

            string panel = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            Assert(panel.Contains("Recent Agreement Proposal", StringComparison.Ordinal) &&
                   panel.Contains("Proposed=T355, Refused=T356", StringComparison.Ordinal) &&
                   panel.Contains("`Status=Proposed`", StringComparison.Ordinal) &&
                   !panel.Contains("`Status=`Proposed``", StringComparison.Ordinal) &&
                   panel.Contains("Title=Grand Accord", StringComparison.Ordinal) &&
                   panel.Contains("Initiator=unknown, Signer=unknown, Proposed=unknown", StringComparison.Ordinal) &&
                   !panel.Contains("E-1", StringComparison.Ordinal) &&
                   !panel.Contains("T-1", StringComparison.Ordinal) &&
                   !panel.Contains("[OUTBOUND", StringComparison.Ordinal),
                $"Diplomacy panel misformatted pending agreement/treaty rows:\n{panel}");

            // Legitimate outbound treaty with known signer still renders [OUTBOUND].
            rel.PendingTreatyPropositions[0].InitiatorEmpireIndex = 0;
            rel.PendingTreatyPropositions[0].SignerEmpireIndex = 2;
            rel.PendingTreatyPropositions[0].TurnProposed = 357;
            string outboundPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            Assert(outboundPanel.Contains("Initiator=E0, Signer=E2, Proposed=T357", StringComparison.Ordinal) &&
                   outboundPanel.Contains("[OUTBOUND — Awaiting Empire #2's same-turn response before Turn End]", StringComparison.Ordinal),
                $"Legitimate outbound treaty must remain labeled [OUTBOUND]:\n{outboundPanel}");
        });

        run("SR08-SocDiplo-3: CongressPanel hides negative NextSessionTurnBegin and SurrenderReadout prints Flags=`unknown` when blank", () =>
        {
            var view = BuildDiplomacyView(viewer: 0);
            view.Diplomacy.InternationalCongress = new InternationalVoteStateDto
            {
                SnapshotKnown = true,
                ViewerEmpireIndex = 0,
                IsCivicVoteUnlocked = true,
                AnyActiveCivicVote = true,
                NextSessionLeaderEmpireIndex = 2,
                NextSessionTurnBegin = -1,
                ActiveCivicVote = new InternationalCivicVoteDto
                {
                    CivicName = "Civic_Test",
                    State = "Active",
                    TurnBegin = 350,
                    TurnEnd = 360,
                    SessionLeaderEmpireIndex = 2,
                    MyBallotKnown = true,
                    MyChoiceIndex = -1
                }
            };
            string congress = EnginePanelInspector.InspectPanel(view, "diplomacy", "congress");
            Assert(congress.Contains("Next leader E2", StringComparison.Ordinal) &&
                   !congress.Contains("on T-1", StringComparison.Ordinal),
                $"CongressPanel must omit negative NextSessionTurnBegin:\n{congress}");

            view.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto
            {
                OfferReference = new string('c', 64),
                WinnerEmpireIndex = 0,
                LoserEmpireIndex = 2,
                EmpireToFill = 0,
                EditorSlot = "ForcedOtherToSurrenderProposition",
                ReceivesEdits = true,
                IncludedTermsComplete = true,
                Status = "None",
                WinnerWarScore = 50f,
                WinnerWarScoreExact = 50m,
                OverallDemandCost = 10f,
                OverallDemandCostExact = 10m,
                IncludedDemandCost = 10f,
                IncludedDemandCostExact = 10m,
                IncludedTerritoriesCost = 0f,
                IncludedTerritoriesCostExact = 0m,
                SubmissionFailureFlags = ""
            });
            string dip = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            Assert(dip.Contains("Flags=`unknown`", StringComparison.Ordinal) &&
                   !dip.Contains("Flags=``", StringComparison.Ordinal),
                $"SurrenderReadout must render Flags=`unknown` when blank:\n{dip}");
        });

        run("SR08-SocDiplo-4: Owned SR-08 files obey line caps, EOL conventions, zero BOM, balanced delimiters, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int Cap, bool RequireLf, bool CheckStrict)[]
            {
                ("src/HumankindArena.CliHost/Panels/SurrenderBalance.cs", 980, true, true),
                ("src/HumankindArena.CliHost/Panels/SurrenderReadout.cs", 980, true, true),
                ("src/HumankindArena.CliHost/Panels/CongressPanel.cs", 980, true, true),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", 945, false, false),
                ("src/HumankindArena.Orchestrator/Tests/SR08SocDiploTests.cs", 980, true, false)
            };

            foreach (var (rel, cap, reqLf, strict) in files)
            {
                string path = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(path);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                if (reqLf) Assert(!raw.Contains('\r'), $"{rel} must use pure LF.");
                int lines = File.ReadAllLines(path).Length;
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (cap <= {cap}).");

                string codeOnly = StripCommentsAndStrings(raw);
                int braces = 0, parens = 0, brackets = 0;
                foreach (char c in codeOnly)
                {
                    if (c == '{') braces++;
                    else if (c == '}') braces--;
                    else if (c == '(') parens++;
                    else if (c == ')') parens--;
                    else if (c == '[') brackets++;
                    else if (c == ']') brackets--;
                    Assert(braces >= 0 && parens >= 0 && brackets >= 0, $"{rel} has unmatched closing delimiter.");
                }
                Assert(braces == 0 && parens == 0 && brackets == 0, $"{rel} has unbalanced delimiters.");

                if (strict)
                {
                    string noComments = StripComments(raw);
                    Assert(!Regex.IsMatch(codeOnly, @"\?\?\s*0\b"), $"{rel} contains '?? 0'.");
                    Assert(!Regex.IsMatch(codeOnly, @"=\s*-1\b"), $"{rel} contains '= -1'.");
                    Assert(!Regex.IsMatch(codeOnly, @"\?\?\s*int\.MaxValue\b"), $"{rel} contains '?? int.MaxValue'.");
                    Assert(!Regex.IsMatch(noComments, @"\.GetValueOrDefault\(\s*\)"), $"{rel} contains zero-arg '.GetValueOrDefault()'.");
                    Assert(!Regex.IsMatch(codeOnly, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}"), $"{rel} contains silent catch.");
                }
            }
        });
    }

    private static EmpireCompleteHumanView BuildDiplomacyView(int viewer) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "sr08-dip",
            LoadId = "sr08-load",
            Turn = 357,
            EmpireIndex = viewer,
            SandboxFrame = 500,
            NumberOfMajorEmpires = 4,
            BridgeVersion = "0.6.20",
            IsAlive = true,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = viewer, IsAlive = true },
                new() { EmpireIndex = 2, IsAlive = true }
            }
        },
        Map = new MapVisionState(),
        Economy = new EconomyAndResourcesState { MoneyStock = 1000f, MoneyStockExact = 1000m, InfluenceStock = 500f, InfluenceStockExact = 500m },
        EraAndCulture = new EraAndCultureState(),
        Religion = new ReligionCompleteState(),
        Technology = new TechnologyCompleteState(),
        Military = new MilitaryCompleteState(),
        Settlements = new List<SettlementCompleteState>(),
        Diplomacy = new DiplomacyCompleteState
        {
            GrievanceViewerEmpireIndex = viewer,
            MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 2,
                    OtherEmpireName = "Empire Two",
                    OtherFactionName = "Faction_Test",
                    OtherIsAlive = true,
                    IsFullyKnown = true,
                    IsAtWar = true,
                    DiplomaticState = "War",
                    Conflict = new EmbassyConflictDto { ViewerEmpireIndex = viewer, PartnerEmpireIndex = 2, RelationState = "War", EffectiveState = "War", SurrenderSlotsRead = true },
                    AvailableActions = new List<DiplomaticActionOptionDto>()
                }
            }
        }
    };

    private static string StripComments(string src)
    {
        var sb = new StringBuilder(src.Length);
        bool inStr = false, inVerbatim = false, inChar = false, inLine = false, inBlock = false;
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            char n = i + 1 < src.Length ? src[i + 1] : '\0';
            if (inLine) { if (c == '\n') { inLine = false; sb.Append(c); } continue; }
            if (inBlock) { if (c == '*' && n == '/') { inBlock = false; i++; } continue; }
            if (inVerbatim) { sb.Append(c); if (c == '"' && n == '"') { sb.Append(n); i++; } else if (c == '"') inVerbatim = false; continue; }
            if (inStr) { sb.Append(c); if (c == '\\' && n != '\0') { sb.Append(n); i++; } else if (c == '"') inStr = false; continue; }
            if (inChar) { sb.Append(c); if (c == '\\' && n != '\0') { sb.Append(n); i++; } else if (c == '\'') inChar = false; continue; }
            if (c == '/' && n == '/') { inLine = true; i++; continue; }
            if (c == '/' && n == '*') { inBlock = true; i++; continue; }
            if (c == '@' && n == '"') { inVerbatim = true; sb.Append(c).Append(n); i++; continue; }
            if (c == '"') { inStr = true; sb.Append(c); continue; }
            if (c == '\'') { inChar = true; sb.Append(c); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static string StripCommentsAndStrings(string src)
    {
        var sb = new StringBuilder(src.Length);
        bool inStr = false, inVerbatim = false, inChar = false, inLine = false, inBlock = false;
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            char n = i + 1 < src.Length ? src[i + 1] : '\0';
            if (inLine) { if (c == '\n') { inLine = false; sb.Append(c); } continue; }
            if (inBlock) { if (c == '*' && n == '/') { inBlock = false; i++; } continue; }
            if (inVerbatim) { if (c == '"' && n == '"') i++; else if (c == '"') inVerbatim = false; continue; }
            if (inStr) { if (c == '\\' && n != '\0') i++; else if (c == '"') inStr = false; continue; }
            if (inChar) { if (c == '\\' && n != '\0') i++; else if (c == '\'') inChar = false; continue; }
            if (c == '/' && n == '/') { inLine = true; i++; continue; }
            if (c == '/' && n == '*') { inBlock = true; i++; continue; }
            if (c == '@' && n == '"') { inVerbatim = true; i++; continue; }
            if (c == '"') { inStr = true; continue; }
            if (c == '\'') { inChar = true; continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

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
        if (!condition) throw new InvalidOperationException("SR08-SocDiplo assertion failed: " + message);
    }
}
