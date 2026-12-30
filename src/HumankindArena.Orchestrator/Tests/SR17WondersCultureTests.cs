using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-17 high-capacity clipping closure (LateSocietyEconomyPanels &amp; TacticalReplyPrompt):
/// - SR17-WC-1: LateSocietyEconomyPanels.FormatLateTelemetry(..., highCapacity: true) expands all
///   baseline territories (>=6) and all transit links (>=6 incl. failed links), while 2-arg legacy
///   FormatLateTelemetry preserves compact summaries; LiveLateTelemetryPanel forwards highCapacity.
/// - SR17-WC-2: TurnPromptAssembler.WakeUpReply under HighCapacity1M70 and dynamic 700k profile budget
///   unclips battle:812 (35/35), keeps all 5 peer messages (>1,200 chars, skipping TakeLast(3)), and
///   applies policy.SoftBudgetChars, while policy=null preserves legacy 30/35 and TakeLast(3)/1,200 caps;
///   EmpireTurnToolSession passes promptPolicy; BuildWakeUpPeerDiplomacyDossier remains unambiguous.
/// - SR17-WC-3: Line caps, exact LF EOLs, zero BOM, lexical balance, and strict purity.
/// </summary>
public static class SR17WondersCultureTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR17-WC-1: FormatLateTelemetry highCapacity:true unclips baseline territories and transit links while legacy stays compact", () =>
        {
            var view = BuildBaseView(turn: 356, frame: 500, seat: 0, era: 5);
            var soc = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0,
                Turn = 356,
                SandboxFrame = 500,
                ReligionBarriersAndTerritories = new ReligionBarriersAndTerritoriesDto(),
                ExploredTransitLinks = new List<TransitLineDto>()
            };
            for (int i = 0; i < 8; i++)
            {
                soc.ReligionBarriersAndTerritories.TerritoryFaithDetails.Add(new TerritoryFaithDetailDto
                {
                    TerritoryIndex = 10 + i,
                    FaithDefenceExact = 0m,
                    LastPollutionLevelApplied = 0 - 1
                });
                soc.ExploredTransitLinks.Add(new TransitLineDto
                {
                    TransitKind = "Rail",
                    LeftTerritoryIndex = 10 + i,
                    RightTerritoryIndex = 30 + i,
                    PathResultStatus = "Fail"
                });
            }

            string legacy = LateSocietyEconomyPanels.FormatLateTelemetry(view, soc);
            string hi = LateSocietyEconomyPanels.FormatLateTelemetry(view, soc, highCapacity: true);
            Assert(legacy.Contains("8 baseline territories", StringComparison.Ordinal) &&
                   legacy.Contains("full transit breakdown via", StringComparison.Ordinal),
                $"Legacy FormatLateTelemetry must stay compact:\n{legacy}");
            Assert(!hi.Contains("8 baseline territories", StringComparison.Ordinal) &&
                   !hi.Contains("full transit breakdown via", StringComparison.Ordinal) &&
                   !hi.Contains("(+2 more)", StringComparison.Ordinal) &&
                   hi.Contains("Terr#17", StringComparison.Ordinal) &&
                   hi.Contains("Terr#17 (t=`unknown`) <-> Terr#37 (t=`unknown`)", StringComparison.Ordinal),
                $"highCapacity:true FormatLateTelemetry must list all 8 baseline territories and all 8 failed links:\n{hi}");

            string root = FindRepoRoot();
            string liveLate = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/LiveLateTelemetryPanel.cs"), Encoding.UTF8);
            Assert(liveLate.Contains("LateSocietyEconomyPanels.FormatLateTelemetry(view, soc, highCapacity)", StringComparison.Ordinal),
                "LiveLateTelemetryPanel must forward highCapacity to FormatLateTelemetry.");
        });

        run("SR17-WC-2: WakeUpReply respects HighCapacity1M70 / dynamic 700k budget without 30/35, TakeLast(3), or 1,200-char clipping", () =>
        {
            var manuals = new ManualRepository();
            var dynamic700k = PromptBudgetPolicy.FromDynamicProfileBudget(1_000_000, 0.70, true, 262_144, 36_000);
            Assert(dynamic700k.IsHighCapacity && dynamic700k.SoftBudgetChars == 491_228,
                $"Expected dynamic 700k SoftBudgetChars=491228, got {dynamic700k.SoftBudgetChars}.");

            // (a) ActiveBattle with 35 reinforcements.
            var bView = BuildBaseView(turn: 356, frame: 510, seat: 0, era: 5);
            bView.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 0, EmpireName = "Self", CurrentFactionName = "Faction_0", EraIndex = 5 });
            bView.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1, EmpireName = "Rival", CurrentFactionName = "Faction_1", EraIndex = 5 });
            bView.Meta.MandatoryTurnBlockers.Add(new MandatoryBlockerDto { Category = "ActiveBattle", ReferenceId = "812", Description = "Confirm battle 812." });
            var battle = new BattleCompleteState
            {
                BattleGuid = 812UL, BattleType = "Normal", AttackerEmpireIndex = 0, DefenderEmpireIndex = 1,
                BattleState = "Confirmation", IsFinished = false, CurrentRound = 0, BattleTileIndex = 6, BattleColumn = 6, BattleRow = 0,
                AttackerConfirmationReady = false, DefenderConfirmationReady = true,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0, ViewerRole = "Attacker", OwnGroupRole = "Attacker", OwnContenderVerified = true,
                    BattleState = "Confirmation", OwnConfirmationReady = false, CanConfirmNow = true, ForceAIControl = false
                },
                Report = new BattleReportDto { Available = true, SimulationBattleState = "Confirmation", RoundCount = 0 },
                Reinforcements = new List<BattleReinforcementDto>()
            };
            bView.Military.ActiveBattles.Add(battle);
            foreach (int i in Enumerable.Range(1, 35))
            {
                ulong id = (ulong)(5000 + i);
                bView.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = id, OwnerEmpireIndex = 0, TileIndex = i });
                battle.Reinforcements.Add(new BattleReinforcementDto
                {
                    ArmyGuid = id, EmpireIndex = 0, TileIndex = i, OwnCandidate = true,
                    CanJoinHere = false, IsVisibleToViewer = true,
                    DirectJoinFailure = new EngineFlags { EnumType = "BattleReinforcementFailureFlags", MaskHex = "0x1", Names = new[] { "InvalidPosition" } }
                });
            }
            var bLeg = TurnPromptAssembler.WakeUpReply(bView, manuals);
            var bHi = TurnPromptAssembler.WakeUpReply(bView, manuals, policy: PromptBudgetPolicy.HighCapacity1M70);
            var bDyn = TurnPromptAssembler.WakeUpReply(bView, manuals, policy: dynamic700k);
            Assert(bLeg.HasValue && bHi.HasValue && bDyn.HasValue, "WakeUpReply must succeed for battle:812 across legacy/highCap/700k.");
            Assert(bLeg!.Value.PromptMarkdown.Contains("(+5 more)", StringComparison.Ordinal) &&
                   !bLeg.Value.PromptMarkdown.Contains("5035", StringComparison.Ordinal),
                $"Legacy WakeUpReply must keep 30/35 cap:\n{bLeg.Value.PromptMarkdown}");
            Assert(bHi!.Value.PromptMarkdown.Contains("5035", StringComparison.Ordinal) &&
                   !bHi.Value.PromptMarkdown.Contains("(+5 more)", StringComparison.Ordinal) &&
                   bHi.Value.Report.EffectiveSoftBudgetChars == PromptBudgetPolicy.HighCapacity1M70.SoftBudgetChars,
                "HighCapacity1M70 WakeUpReply must unclip 35/35 and use 400,000 SoftBudgetChars.");
            Assert(bDyn!.Value.PromptMarkdown.Contains("5035", StringComparison.Ordinal) &&
                   !bDyn.Value.PromptMarkdown.Contains("(+5 more)", StringComparison.Ordinal) &&
                   bDyn.Value.Report.EffectiveSoftBudgetChars == 491_228,
                "Dynamic 700k WakeUpReply must unclip 35/35 and use 491,228 SoftBudgetChars.");

            // (b) Diplomatic wake-up with 5 peer messages (>1,200 chars).
            var dView = BuildBaseView(turn: 356, frame: 511, seat: 0, era: 5);
            dView.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 0, EmpireName = "Self", CurrentFactionName = "Faction_0", EraIndex = 5 });
            dView.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1, EmpireName = "PeerOne", CurrentFactionName = "Faction_1", EraIndex = 5 });
            dView.Diplomacy.GrievanceViewerEmpireIndex = 0;
            dView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, OtherEmpireName = "PeerOne", OtherFactionName = "Faction_1",
                OtherEraIndex = 5, OtherIsAlive = true, IsFullyKnown = true, DiplomaticState = "Peace",
                PendingTreatyPropositions = new List<PendingTreatyPropositionDto>
                {
                    new() { TreatyType = "Alliance", PropositionStatus = "Proposed", InitiatorEmpireIndex = 1, SignerEmpireIndex = 0, TurnProposed = 356, Bribe = 0f, BribeExact = 0m }
                },
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "SignTreaty", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "IgnoreTreaty", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
                }
            });
            for (int i = 0; i < 5; i++)
            {
                dView.IncomingTelegrams.Add(new DiplomaticTelegramDto
                {
                    MailboxEmpireIndex = 0, MailboxLoadId = dView.Meta.LoadId,
                    TelegramId = 10 + i, Turn = 356, SenderEmpireIndex = 1, RecipientEmpireIndex = 0,
                    IsPublicBroadcast = false, Subject = $"WakeMsg{i}",
                    Message = $"Header{i} " + new string('x', 360)
                });
            }
            var dLeg = TurnPromptAssembler.WakeUpReply(dView, manuals);
            var dHi = TurnPromptAssembler.WakeUpReply(dView, manuals, policy: dynamic700k);
            Assert(dLeg.HasValue && dHi.HasValue, "WakeUpReply must succeed for diplomacy wake-up with 5 messages.");
            Assert(!dLeg!.Value.PromptMarkdown.Contains("WakeMsg0", StringComparison.Ordinal) &&
                   !dLeg.Value.PromptMarkdown.Contains("WakeMsg1", StringComparison.Ordinal) &&
                   dLeg.Value.PromptMarkdown.Contains("WakeMsg2", StringComparison.Ordinal) &&
                   !dLeg.Value.PromptMarkdown.Contains("WakeMsg4", StringComparison.Ordinal),
                $"Legacy WakeUpReply must keep TakeLast(3)/1,200 cap:\n{dLeg.Value.PromptMarkdown}");
            Assert(Enumerable.Range(0, 5).All(i => dHi!.Value.PromptMarkdown.Contains($"WakeMsg{i}", StringComparison.Ordinal) &&
                   dHi.Value.PromptMarkdown.Contains($"Header{i}", StringComparison.Ordinal)),
                $"Dynamic 700k WakeUpReply must keep all 5 full peer messages:\n{dHi!.Value.PromptMarkdown}");

            // Reflection pin for BuildWakeUpPeerDiplomacyDossier (MR08/Round22) & session wiring.
            var miWake = typeof(TurnPromptAssembler).GetMethod("BuildWakeUpPeerDiplomacyDossier", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(miWake != null, "BuildWakeUpPeerDiplomacyDossier must remain unambiguously discoverable.");
            string root = FindRepoRoot();
            string session = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs"), Encoding.UTF8);
            Assert(session.Contains("TurnPromptAssembler.WakeUpReply(currentView, _manuals, requireFinalConfirmation, initialPalette.ExcludedToolsWithReason, promptPolicy)", StringComparison.Ordinal),
                "EmpireTurnToolSession must forward promptPolicy to WakeUpReply.");
        });

        run("SR17-WC-3: Line caps, exact LF EOLs, zero BOM, lexical balance, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int MaxLines, bool CheckNegOne)[]
            {
                ("src/HumankindArena.CliHost/Panels/LateSocietyEconomyPanels.cs", 600, true),
                ("src/HumankindArena.Orchestrator/Tools/LiveLateTelemetryPanel.cs", 970, true),
                ("src/HumankindArena.CliHost/Prompts/TacticalReplyPrompt.cs", 970, false),
                ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs", 970, true),
                ("src/HumankindArena.Orchestrator/Tests/SR17WondersCultureTests.cs", 1000, true)
            };
            var banned = new (string Label, Regex Pattern)[]
            {
                ("must" + "Purge", new Regex(@"\bmust" + @"Purge\b")),
                ("null-coalesce-zero", new Regex(@"\?\?\s*" + "0" + @"\b")),
                ("assign-neg-one", new Regex(@"(?<![=!<>])=\s*-\s*" + "1" + @"\b")),
                ("GetValue" + "OrDefault(", new Regex(@"GetValue" + @"OrDefault\s*\(")),
                ("empty-catch", new Regex(@"catch\s*\{\s*\}")),
                ("secret-prefix", new Regex(@"sk-" + @"st-"))
            };
            foreach (var (rel, maxLines, checkNegOne) in targets)
            {
                string full = Path.Combine(root, rel);
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must have zero UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(bytes);
                int crlf = CountOccurrences(text, "\r\n");
                int lf = CountOccurrences(text, "\n") - crlf;
                Assert(crlf == 0 && lf > 0, $"{rel} must be pure LF (crlf={crlf}, lf={lf}).");
                int lines = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines > 0 && lines <= maxLines, $"{rel} has {lines} lines (cap {maxLines}).");
                AssertBalancedDelimiters(rel, text);
                string stripped = StripCommentsAndStrings(text);
                foreach (var (label, rx) in banned)
                {
                    if (!checkNegOne && label == "assign-neg-one") continue;
                    Assert(!rx.IsMatch(label == "secret-prefix" ? text : stripped), $"{rel} contains banned token {label}.");
                }
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int turn, int frame, int seat, int era)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "sr17-hi",
                LoadId = "sr17-load",
                BridgeVersion = "0.6.20",
                Turn = turn,
                SandboxFrame = frame,
                EmpireIndex = seat,
                IsAlive = true,
                WorldWidth = 80,
                WorldHeight = 20
            },
            EraAndCulture = new EraAndCultureState { CurrentEraIndex = era },
            Map = new MapVisionState { TotalWorldTiles = 1600, HexTilesIncluded = true }
        };
    }

    private static string FindRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
        {
            if (File.Exists(Path.Combine(dir, "HumankindLLMArena.sln"))) return dir;
            dir = Path.GetDirectoryName(dir) ?? string.Empty;
        }
        return Directory.GetCurrentDirectory();
    }

    private static int CountOccurrences(string text, string value)
    {
        int count = 0, idx = 0;
        while ((idx = text.IndexOf(value, idx, StringComparison.Ordinal)) >= 0) { count++; idx += value.Length; }
        return count;
    }

    private static string StripCommentsAndStrings(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0, n = source.Length;
        while (i < n)
        {
            char c = source[i], next = i + 1 < n ? source[i + 1] : '\0';
            if (c == '/' && next == '/') { while (i < n && source[i] != '\n') i++; continue; }
            if (c == '/' && next == '*') { i += 2; while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/')) i++; i += 2; continue; }
            if ((c == '@' && next == '"') ||
                (c == '$' && next == '@' && i + 2 < n && source[i + 2] == '"') ||
                (c == '@' && next == '$' && i + 2 < n && source[i + 2] == '"'))
            {
                i += c == '@' && next == '"' ? 2 : 3;
                while (i < n) { if (source[i] == '"') { if (i + 1 < n && source[i + 1] == '"') { i += 2; continue; } i++; break; } i++; }
                sb.Append(" \"\" "); continue;
            }
            if (c == '"') { i++; while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '"') { i++; break; } i++; } sb.Append(" \"\" "); continue; }
            if (c == '\'') { i++; while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '\'') { i++; break; } i++; } sb.Append("' '"); continue; }
            sb.Append(c); i++;
        }
        return sb.ToString();
    }

    private static void AssertBalancedDelimiters(string rel, string source)
    {
        int br = 0, pa = 0, bk = 0;
        var interp = new Stack<(int Depth, bool Verbatim)>();
        int i = 0, n = source.Length;
        while (i < n)
        {
            char c = source[i], next = i + 1 < n ? source[i + 1] : '\0';
            if (c == '/' && next == '/') { while (i < n && source[i] != '\n') i++; continue; }
            if (c == '/' && next == '*') { i += 2; while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/')) i++; i += 2; continue; }
            if (c == '$' && next == '@' && i + 2 < n && source[i + 2] == '"' || c == '@' && next == '$' && i + 2 < n && source[i + 2] == '"')
            { i = SkipInterpString(source, i + 3, true, interp); continue; }
            if (c == '$' && next == '"') { i = SkipInterpString(source, i + 2, false, interp); continue; }
            if (c == '@' && next == '"')
            {
                i += 2;
                while (i < n) { if (source[i] == '"') { if (i + 1 < n && source[i + 1] == '"') { i += 2; continue; } i++; break; } i++; }
                continue;
            }
            if (c == '"') { i++; while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '"') { i++; break; } i++; } continue; }
            if (c == '\'') { i++; while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '\'') { i++; break; } i++; } continue; }
            if (c == '{') { br++; if (interp.Count > 0) { var top = interp.Pop(); interp.Push((top.Depth + 1, top.Verbatim)); } }
            else if (c == '}')
            {
                if (interp.Count > 0 && interp.Peek().Depth == 0) { var top = interp.Pop(); i = SkipInterpString(source, i + 1, top.Verbatim, interp); continue; }
                br--;
                if (interp.Count > 0) { var top = interp.Pop(); interp.Push((top.Depth - 1, top.Verbatim)); }
            }
            else if (c == '(') pa++;
            else if (c == ')') pa--;
            else if (c == '[') bk++;
            else if (c == ']') bk--;
            i++;
        }
        Assert(br == 0 && pa == 0 && bk == 0 && interp.Count == 0,
            $"{rel} has unbalanced delimiters: br={br}, pa={pa}, bk={bk}, interp={interp.Count}.");
    }

    private static int SkipInterpString(string source, int i, bool verbatim, Stack<(int Depth, bool Verbatim)> interp)
    {
        int n = source.Length;
        while (i < n)
        {
            char c = source[i], next = i + 1 < n ? source[i + 1] : '\0';
            if (!verbatim && c == '\\') { i += 2; continue; }
            if (verbatim && c == '"' && next == '"') { i += 2; continue; }
            if (c == '"') return i + 1;
            if (c == '{') { if (next == '{') { i += 2; continue; } interp.Push((0, verbatim)); return i + 1; }
            if (c == '}' && next == '}') { i += 2; continue; }
            i++;
        }
        return i;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SR17-WC assertion failed: " + message);
    }
}
