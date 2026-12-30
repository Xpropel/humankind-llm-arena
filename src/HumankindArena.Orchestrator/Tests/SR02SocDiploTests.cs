using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-02 Society &amp; Diplomacy verification suite:
/// - SR02-SocDiplo-1: PanelInspectorCore.InspectPanel 8-param overload wires highCapacity to DiplomaticMailbox.
/// - SR02-SocDiplo-2: ViewPanel.cs wires HighCapacity to ResearchGroups/DiplomaticMailbox.Groups/InspectPanel
///   while preserving PlayerPanelTests bare-offline paging and MR18-Gamma-2 7-param literal anchor.
/// - SR02-SocDiplo-3: LateTelemetryInlineSummaries mirrors SR02/SR08 IL proof (EndTurnPass_UpdateTimers &amp;
///   StatusInfo::get_HasDuration) using exact native int.MaxValue sentinel (R23).
/// - SR02-SocDiplo-4: ResearchTreePanel.TryParseEraSelector uses int? with zero era = -1 sentinel.
/// - SR02-SocDiplo-5: LateSocietyEconomyPanels.FormatTransitNetwork unthrottles failed links in HighCapacity
///   mode while preserving legacy &gt;= 6 collapse on 2-arg/4-arg overloads.
/// - SR02-SocDiplo-6: SocietyAndDiplomacyDiffVerifier removes Take(6) plus line caps, EOL, BOM, braces, strict purity.
/// </summary>
public static class SR02SocDiploTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR02-SocDiplo-1: PanelInspectorCore.InspectPanel 8-param overload wires highCapacity to DiplomaticMailbox", () =>
        {
            var view = BuildMailboxView(15);

            string legacy = EnginePanelInspector.InspectPanel(view, "messages", null, null, null, null, null);
            Assert(legacy.Contains("Page 1/2", StringComparison.Ordinal) &&
                   legacy.Contains("Msg15", StringComparison.Ordinal) &&
                   !legacy.Contains("Msg07", StringComparison.Ordinal),
                "7-param InspectPanel must preserve default 8-row message paging:\n" + legacy);

            string hi = EnginePanelInspector.InspectPanel(view, "messages", null, null, null, null, null, highCapacity: true);
            Assert(hi.Contains("Page 1/1", StringComparison.Ordinal) &&
                   hi.Contains("Msg01", StringComparison.Ordinal) &&
                   hi.Contains("Msg15", StringComparison.Ordinal) &&
                   !hi.Contains("Earlier messages:", StringComparison.Ordinal),
                "8-param InspectPanel(highCapacity: true) must render all 15 messages on Page 1/1:\n" + hi);
        });

        run("SR02-SocDiplo-2: ViewPanel wires HighCapacity safely while preserving PlayerPanelTests and MR18-Gamma-2", () =>
        {
            string repo = FindRepoRoot();
            string src = ReadRepo(repo, "src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.ViewPanel.cs");
            Assert(src.Contains("ResolvePanelHighCapacity(ctx)", StringComparison.Ordinal) &&
                   src.Contains("EnginePanelInspector.ResearchGroups(view, selection, pageSize: null, highCapacity: highCapacity)", StringComparison.Ordinal) &&
                   src.Contains("DiplomaticMailbox.Groups(view, selection, pageSize: null, highCapacity: highCapacity)", StringComparison.Ordinal) &&
                   src.Contains("panelMatchRules, panelLiveRules, highCapacity: true)", StringComparison.Ordinal) &&
                   src.Contains("panelMatchRules, panelLiveRules);", StringComparison.Ordinal),
                "ViewPanel.cs must wire highCapacity to ResearchGroups, DiplomaticMailbox.Groups, and 8-param InspectPanel while preserving the 7-param MR18-Gamma-2 call.");

            // Bare offline ToolSessionContext (Bridge == null && Recorder == null) stays on legacy paging.
            var view = BuildEraTechView(13, eraIndex: 5);
            var ctx = new ToolSessionContext(view.Meta.Turn, view.Meta.EmpireIndex, new ArenaMatchConfig(), null!, new ManualRepository(), null!);
            const string argsJson = "{\"tab\":\"research\",\"targetId\":\"era:5\",\"page\":1}";
            var outcome = new InspectionAndMetaToolHandler().ExecuteAsync(
                ctx,
                new LlmToolCall { Id = "sr02-vp", Name = "view_panel", ArgumentsJson = argsJson },
                TurnToolCatalog.AllSpecs["view_panel"],
                TurnToolCatalog.ParseArgumentsToStringMap("view_panel", argsJson),
                view,
                System.Threading.CancellationToken.None).GetAwaiter().GetResult();
            Assert(outcome.Succeeded && outcome.Feedback.StartsWith("[Panel page 1/3 | next page=2]", StringComparison.Ordinal),
                "Bare offline ViewPanel context must preserve legacy 3-page research navigation: " + outcome.Feedback);
        });

        run("SR02-SocDiplo-3: LateTelemetryInlineSummaries mirrors SR02 IL proof for StatusManager and HasDuration", () =>
        {
            string repo = FindRepoRoot();
            string src = ReadRepo(repo, "src/HumankindArena.CliHost/Panels/LateTelemetryInlineSummaries.cs");
            Assert(Regex.Matches(src, @"1_000_000_000").Count == 0 &&
                   src.Contains("internal const int PermanentStatusDurationSentinel = int.MaxValue;", StringComparison.Ordinal),
                "LateTelemetryInlineSummaries.cs must use exact native int.MaxValue sentinel with zero 1_000_000_000 literals (R23).");
            Assert(src.Contains("SR02_status_and_era1_2.il.txt:455-598", StringComparison.Ordinal) &&
                   src.Contains("EndTurnPass_UpdateTimers", StringComparison.Ordinal) &&
                   src.Contains("get_HasDuration()", StringComparison.Ordinal) &&
                   src.Contains("HasNativeStatusDuration", StringComparison.Ordinal),
                "LateTelemetryInlineSummaries.cs must cite SR02 IL proof and expose HasNativeStatusDuration.");

            Assert(!LateTelemetryInlineSummaries.HasNativeStatusDuration(null), "null must not have duration.");
            Assert(!LateTelemetryInlineSummaries.HasNativeStatusDuration(new ActiveStatusDto { RemainingTurns = int.MaxValue }), "int.MaxValue must return false.");
            Assert(!LateTelemetryInlineSummaries.HasNativeStatusDuration(new ActiveStatusDto { RemainingTurns = -3 }), "negative RemainingTurns must return false.");
            Assert(LateTelemetryInlineSummaries.HasNativeStatusDuration(new ActiveStatusDto { RemainingTurns = 0 }), "0 must return true.");
            Assert(LateTelemetryInlineSummaries.HasNativeStatusDuration(new ActiveStatusDto { RemainingTurns = 4 }), "positive must return true.");

            Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = int.MaxValue, InitialDuration = int.MaxValue }) == "permanent", "int.MaxValue => permanent.");
            Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 1_000_000_000, InitialDuration = 1_000_000_000 }) == "1000000000/1000000000t", "1_000_000_000 => finite (R23).");
            Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 2_147_483_646, InitialDuration = 2_147_483_646 }) == "2147483646/2147483646t", "2_147_483_646 => finite (R23).");
            Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = -3, InitialDuration = 5 }) == "unknown", "negative => unknown (never permanent or -3/5t).");
            Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 0, InitialDuration = 0 }) == "0t", "0/0 => 0t.");
        });

        run("SR02-SocDiplo-4: ResearchTreePanel.TryParseEraSelector uses int? with zero era = -1 sentinel", () =>
        {
            string repo = FindRepoRoot();
            string src = ReadRepo(repo, "src/HumankindArena.CliHost/Panels/ResearchTreePanel.cs");
            Assert(src.Contains("private static int? TryParseEraSelector(string query)", StringComparison.Ordinal) &&
                   !Regex.IsMatch(StripCommentsAndStrings(src), @"\bera\s*=\s*-1\b"),
                "ResearchTreePanel.cs must use nullable int? TryParseEraSelector with zero era = -1 sentinel.");

            var view = BuildEraTechView(3, eraIndex: 0);
            string era0 = EnginePanelInspector.InspectPanel(view, "research", "era:0");
            Assert(era0.Contains("Technology_Era0_Test01", StringComparison.Ordinal),
                "era:0 must remain valid with nullable TryParseEraSelector:\n" + era0);

            string bad = EnginePanelInspector.InspectPanel(view, "research", "era:abc");
            Assert(bad.Contains("Use view_panel(tab=\"research\"", StringComparison.Ordinal),
                "Malformed era:abc must return ResearchHint:\n" + bad);
        });

        run("SR02-SocDiplo-5: LateSocietyEconomyPanels.FormatTransitNetwork unthrottles failed links in HighCapacity mode", () =>
        {
            var view = BuildEraTechView(0, eraIndex: 2);
            var links = new List<TransitLineDto>();
            for (int i = 1; i <= 8; i++)
            {
                links.Add(new TransitLineDto
                {
                    TransitKind = "PrimaryLandTransit",
                    LeftTerritoryIndex = i,
                    RightTerritoryIndex = 100 + i,
                    LeftEndpointTileIndex = 10 + i,
                    RightEndpointTileIndex = 200 + i,
                    TransitConnexionFlags = "SameEmpire",
                    PathResultStatus = "Fail",
                    PathStepCount = null
                });
            }

            string legacy = LateSocietyEconomyPanels.FormatTransitNetwork(view, links);
            Assert(legacy.Contains("Failed/unreachable transit pairs (8)", StringComparison.Ordinal) &&
                   legacy.Contains("(+2 more)", StringComparison.Ordinal) &&
                   !legacy.Contains("Path=`Fail`", StringComparison.Ordinal),
                "Legacy 2-arg FormatTransitNetwork must preserve >= 6 failed collapse:\n" + legacy);

            string hi = LateSocietyEconomyPanels.FormatTransitNetwork(view, links, kindFilter: null, territoryFilter: null, highCapacity: true);
            Assert(!hi.Contains("Failed/unreachable transit pairs", StringComparison.Ordinal) &&
                   !hi.Contains("(+2 more)", StringComparison.Ordinal) &&
                   hi.Contains("Path=`Fail`", StringComparison.Ordinal),
                "HighCapacity FormatTransitNetwork must render all 8 failed links verbatim:\n" + hi);
            for (int i = 1; i <= 8; i++)
            {
                Assert(hi.Contains("(t=`" + (10 + i).ToString(CultureInfo.InvariantCulture) + "`)", StringComparison.Ordinal),
                    "HighCapacity FormatTransitNetwork omitted failed link #" + i + ":\n" + hi);
            }
        });

        run("SR02-SocDiplo-6: SocietyAndDiplomacyDiffVerifier drops Take(6) and all SR-02 files meet hygiene caps", () =>
        {
            string repo = FindRepoRoot();
            string diffSrc = ReadRepo(repo, "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SocietyAndDiplomacyDiffVerifier.cs");
            Assert(!diffSrc.Contains("statusOrder.Take(6)", StringComparison.Ordinal) &&
                   diffSrc.Contains("statusOrder.Select(tag =>", StringComparison.Ordinal),
                "SocietyAndDiplomacyDiffVerifier.cs must emit all new city statuses without Take(6).");

            var files = new (string Rel, int MaxLines, bool RequireLf)[]
            {
                ("src/HumankindArena.CliHost/Panels/PanelInspectorCore.cs", 970, false),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.ViewPanel.cs", 550, true),
                ("src/HumankindArena.CliHost/Panels/LateTelemetryInlineSummaries.cs", 970, true),
                ("src/HumankindArena.CliHost/Panels/ResearchTreePanel.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/LateSocietyEconomyPanels.cs", 600, true),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SocietyAndDiplomacyDiffVerifier.cs", 971, true),
                ("src/HumankindArena.Orchestrator/Tests/SR02SocDiploTests.cs", 970, true)
            };

            string[] badPatterns =
            {
                @"\?\?\s*0\b",
                @"\?\?\s*int\.MaxValue\b",
                @"\bcatch\s*\{\s*\}"
            };

            foreach (var entry in files)
            {
                string full = Path.Combine(repo, entry.Rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), "Missing file: " + entry.Rel);
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    entry.Rel + " must not have UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                if (entry.RequireLf)
                    Assert(!raw.Contains('\r'), entry.Rel + " must use pure LF.");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= entry.MaxLines,
                    entry.Rel + " has " + lines + " lines (cap " + entry.MaxLines + ").");
                string code = StripCommentsAndStrings(raw);
                Assert(CountBraces(code) == 0, entry.Rel + " has unbalanced braces.");
                if (!entry.Rel.EndsWith("SR02SocDiploTests.cs", StringComparison.Ordinal))
                {
                    foreach (string pat in badPatterns)
                        Assert(!Regex.IsMatch(code, pat), entry.Rel + " matches forbidden strict pattern: " + pat);
                }
            }
        });
    }

    private static EmpireCompleteHumanView BuildMailboxView(int count)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                GameId = "sr02-mail-game",
                LoadId = "sr02-mail-load",
                EmpireIndex = 0,
                NumberOfMajorEmpires = 4,
                Turn = 180,
                SandboxFrame = 200,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new FameStandingDto { EmpireIndex = 1, IsAlive = true }
                }
            },
            Diplomacy = new DiplomacyCompleteState
            {
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new MajorDiplomaticRelationDto
                    {
                        OtherEmpireIndex = 1,
                        IsFullyKnown = true,
                        OtherIsAlive = true,
                        DiplomaticState = "Peace"
                    }
                }
            },
            IncomingTelegrams = new List<DiplomaticTelegramDto>()
        };

        for (int i = 1; i <= count; i++)
        {
            view.IncomingTelegrams.Add(new DiplomaticTelegramDto
            {
                TelegramId = i,
                MailboxEmpireIndex = 0,
                MailboxLoadId = "sr02-mail-load",
                SenderEmpireIndex = 1,
                RecipientEmpireIndex = 0,
                IsPublicBroadcast = false,
                Turn = 160 + i,
                Subject = "Subj" + i.ToString("D2", CultureInfo.InvariantCulture),
                Message = "Msg" + i.ToString("D2", CultureInfo.InvariantCulture)
            });
        }
        return view;
    }

    private static EmpireCompleteHumanView BuildEraTechView(int count, int eraIndex)
    {
        var all = new List<TechnologyNodeDto>();
        for (int i = 1; i <= count; i++)
        {
            all.Add(new TechnologyNodeDto
            {
                DefinitionName = "Technology_Era" + eraIndex.ToString(CultureInfo.InvariantCulture) + "_Test" + i.ToString("D2", CultureInfo.InvariantCulture),
                LocalizedName = "Era" + eraIndex.ToString(CultureInfo.InvariantCulture) + " Test Tech " + i.ToString("D2", CultureInfo.InvariantCulture),
                EraIndex = eraIndex,
                State = "LockedByEra",
                IsEraLocked = true,
                Prerequisites = new List<string>(),
                ExactUnlocks = new List<string>(),
                UnlockedConstructibles = new List<string>(),
                UnlockedActions = new List<string>(),
                UnlockedBy = new List<string>()
            });
        }

        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                GameId = "sr02-tech-game",
                LoadId = "sr02-tech-load",
                EmpireIndex = 0,
                NumberOfMajorEmpires = 4,
                Turn = 180,
                SandboxFrame = 200,
                IsAlive = true
            },
            EraAndCulture = new EraAndCultureState { CurrentEraIndex = eraIndex },
            Technology = new TechnologyCompleteState
            {
                CompletedCount = 0,
                AvailableCount = 0,
                QueueObserved = true,
                Queue = new List<QueuedTechnologyDto>(),
                AllTechnologies = all
            },
            Diplomacy = new DiplomacyCompleteState()
        };
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

    private static int CountBraces(string code)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}') depth--;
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
            throw new InvalidOperationException("SR02-SocDiplo assertion failed: " + message);
    }
}
