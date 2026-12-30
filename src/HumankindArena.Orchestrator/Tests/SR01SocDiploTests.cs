using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-01 Society &amp; Diplomacy specialist verification suite:
/// - SR01-SocDiplo-1 (MR30-P2-1): diplomacy tool schema states dynamic per-snapshot filtering
///   while preserving canonical actions, 4 gift editor controls, and R47-3 unconstrained ops.
/// - SR01-SocDiplo-2: LateTelemetryInlineSummaries documents native IL permanent sentinel provenance
///   (il_dumps/09c_battle_siege.il.txt:37, R23 int.MaxValue), keeps zero 1_000_000_000 literals, and avoids
///   fabricating negative finite turn counts for unknown/negative status fields.
/// - SR01-SocDiplo-3: DiplomaticMailbox supports explicit pageSize and HighCapacity unthrottling
///   while preserving default 8-row panel / 12-row prompt pagination and rejecting non-positive sizes.
/// - SR01-SocDiplo-4: ResearchTreePanel.ResearchGroups supports explicit pageSize and HighCapacity
///   unthrottling (including locked-tech diagnostics) while preserving default 6-row paging and 8-row preview.
/// - SR01-SocDiplo-5: Line caps, EOL consistency, zero BOM, balanced braces, and strict-gate purity.
/// - SR01-SocDiplo-6 (SR01-P2-1): SurrenderSelection.Check distinguishes Edits vs Submit when no draft exists.
/// </summary>
public static class SR01SocDiploTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR01-SocDiplo-1 (MR30-P2-1): diplomacy tool description explains dynamic filtering and preserves canonical contract", () =>
        {
            var dipSpec = TurnToolCatalog.AllSpecs["diplomacy"];
            var root = JsonSerializer.SerializeToElement(dipSpec.OpenAiDefinition);
            var fn = root.GetProperty("function");
            string fnDesc = fn.GetProperty("description").GetString() ?? string.Empty;
            var actionProp = fn.GetProperty("parameters").GetProperty("properties").GetProperty("action");
            string actionDesc = actionProp.GetProperty("description").GetString() ?? string.Empty;
            var enumValues = actionProp.GetProperty("enum").EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToList();

            Assert(fnDesc.Contains("dynamically filtered", StringComparison.OrdinalIgnoreCase) &&
                   fnDesc.Contains("live snapshot", StringComparison.OrdinalIgnoreCase) &&
                   fnDesc.Contains("not a fixed subset", StringComparison.OrdinalIgnoreCase) &&
                   fnDesc.Contains("treaty/peace/demand/offer", StringComparison.OrdinalIgnoreCase),
                "diplomacy description must clarify dynamic per-snapshot filtering: " + fnDesc);
            Assert(actionDesc.Contains("Live-filtered", StringComparison.OrdinalIgnoreCase),
                "diplomacy.action description must state live filtering: " + actionDesc);

            var expected = DiplomacyActionCanonicalizer.CanonicalActions
                .Concat(new[] { "OpenGift", "SetGiftAmount", "SetGiftEntity", "CancelGift" })
                .ToList();
            Assert(enumValues.SequenceEqual(expected),
                "diplomacy.action static enum must preserve CanonicalActions plus the 4 gift editor controls.");

            foreach (string tool in new[] { "minor_action", "surrender_terms", "consulate_action", "congress_action" })
            {
                var opElem = JsonSerializer.SerializeToElement(TurnToolCatalog.AllSpecs[tool].OpenAiDefinition)
                    .GetProperty("function").GetProperty("parameters").GetProperty("properties").GetProperty("op");
                Assert(opElem.GetProperty("type").GetString() == "string" && !opElem.TryGetProperty("enum", out _),
                    tool + ".op must remain an unconstrained string (R47-3).");
            }
        });

        run("SR01-SocDiplo-2: PermanentStatusDurationSentinel IL provenance and negative-value non-fabrication", () =>
        {
            string repo = FindRepoRoot();
            string inlineSrc = ReadRepo(repo, "src/HumankindArena.CliHost/Panels/LateTelemetryInlineSummaries.cs");
            Assert(Regex.Matches(inlineSrc, @"1_000_000_000").Count == 0 &&
                   inlineSrc.Contains("internal const int PermanentStatusDurationSentinel = int.MaxValue;", StringComparison.Ordinal),
                "LateTelemetryInlineSummaries.cs must use native int.MaxValue sentinel with zero 1_000_000_000 literals (R23).");
            Assert(inlineSrc.Contains("il_dumps/09c_battle_siege.il.txt:37", StringComparison.Ordinal) &&
                   inlineSrc.Contains("Battle.ApplySettlementEconomicsPenaltyIfNeeded", StringComparison.Ordinal) &&
                   inlineSrc.Contains("2147483647", StringComparison.Ordinal),
                "LateTelemetryInlineSummaries.cs must document verified native IL provenance for permanent status duration.");

            Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(null) == "unknown", "null status must be unknown.");
            Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 1_000_000_000, InitialDuration = 1_000_000_000 }) == "1000000000/1000000000t",
                "1_000_000_000 must format as finite duration (not permanent, R23).");
            Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 2_147_483_646, InitialDuration = 2_147_483_646 }) == "2147483646/2147483646t",
                "2_147_483_646 must format as finite duration (not permanent, R23).");
            Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = int.MaxValue, InitialDuration = int.MaxValue }) == "permanent",
                "int.MaxValue sentinel must format as permanent.");
            Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = -5, InitialDuration = int.MaxValue }) == "unknown",
                "Negative RemainingTurns with int.MaxValue InitialDuration must return unknown (R23).");
            Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = -5, InitialDuration = 5 }) == "unknown",
                "Negative RemainingTurns with finite InitialDuration must return unknown rather than -5/5t.");
            Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = -5, InitialDuration = 0 }) == "unknown",
                "Negative RemainingTurns must return unknown rather than -5t.");
            Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 0, InitialDuration = 0 }) == "0t",
                "Native 0/0 status must remain 0t.");
            Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 3, InitialDuration = 5 }) == "3/5t",
                "Finite status 3/5 must remain 3/5t.");
            Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 2, InitialDuration = -5 }) == "2t",
                "Negative InitialDuration with non-negative RemainingTurns must omit InitialDuration.");

            string displayUnknownTurn = LateTelemetryInlineSummaries.FormatActiveStatusDisplay(new ActiveStatusDto
            {
                DefinitionName = "Status_Test_UnknownTurn",
                LocalizedName = "Test Status",
                RemainingTurns = -5,
                InitialDuration = -5,
                TurnWhenApplied = -5,
                State = "Running"
            });
            Assert(displayUnknownTurn.Contains("(unknown, Applied=unknown, State=Running)", StringComparison.Ordinal) &&
                   !displayUnknownTurn.Contains("T-5", StringComparison.Ordinal) &&
                   !displayUnknownTurn.Contains("-5t", StringComparison.Ordinal),
                "FormatActiveStatusDisplay must not fabricate negative turn counts: " + displayUnknownTurn);

            string grpNeg = LateTelemetryInlineSummaries.BuildActiveStatusGroupKey("Unit", new[]
            {
                new ActiveStatusDto { DefinitionName = "Status_A", LocalizedName = "A", RemainingTurns = -5, InitialDuration = -5, State = "Running" }
            });
            Assert(grpNeg.Contains("|unk|unk|", StringComparison.Ordinal),
                "BuildActiveStatusGroupKey must normalize negative durations to unk: " + grpNeg);
        });

        run("SR01-SocDiplo-3: DiplomaticMailbox unthrottles in explicit/HighCapacity modes and preserves default 8/12 paging", () =>
        {
            var view = BuildMailboxView(15);

            // Default panel mode: 8 per page -> 2 pages (p1 newest 15..8, p2 oldest 7..1).
            var defaultGroups = DiplomaticMailbox.Groups(view, null).ToList();
            Assert(defaultGroups.Count == 2, "Default Groups must keep PageSize=8 (15 rows -> 2 pages, got " + defaultGroups.Count + ").");
            Assert(defaultGroups[0].Contains("Msg15", StringComparison.Ordinal) &&
                   defaultGroups[0].Contains("Msg08", StringComparison.Ordinal) &&
                   !defaultGroups[0].Contains("Msg07", StringComparison.Ordinal),
                "Default p1 must contain newest 8 rows (Msg08..Msg15).");
            Assert(defaultGroups[1].Contains("Msg07", StringComparison.Ordinal) &&
                   defaultGroups[1].Contains("Msg01", StringComparison.Ordinal),
                "Default p2 must contain oldest 7 rows (Msg01..Msg07).");

            // Explicit pageSize=10 -> 2 pages (10 + 5).
            var explicitGroups = DiplomaticMailbox.Groups(view, null, pageSize: 10, highCapacity: false).ToList();
            Assert(explicitGroups.Count == 2 &&
                   explicitGroups[0].Contains("Msg06", StringComparison.Ordinal) &&
                   !explicitGroups[0].Contains("Msg05", StringComparison.Ordinal) &&
                   explicitGroups[1].Contains("Msg05", StringComparison.Ordinal) &&
                   explicitGroups[1].Contains("Msg01", StringComparison.Ordinal),
                "Explicit pageSize=10 must show Msg06..Msg15 on p1 and Msg01..Msg05 on p2.");

            // HighCapacity panel mode -> single page with all 15 messages and no pagination link.
            var hiGroups = DiplomaticMailbox.Groups(view, null, pageSize: null, highCapacity: true).ToList();
            Assert(hiGroups.Count == 1 &&
                   hiGroups[0].Contains("Msg01", StringComparison.Ordinal) &&
                   hiGroups[0].Contains("Msg15", StringComparison.Ordinal) &&
                   !hiGroups[0].Contains("Earlier messages:", StringComparison.Ordinal),
                "HighCapacity Groups must render all 15 messages on 1 page without truncation.");

            string hiRender = DiplomaticMailbox.Render(view, null, prompt: false, reportPages: null, promptChars: null, pageSize: null, highCapacity: true);
            Assert(hiRender.Contains("Page 1/1", StringComparison.Ordinal) &&
                   hiRender.Contains("Msg01", StringComparison.Ordinal) &&
                   hiRender.Contains("Msg15", StringComparison.Ordinal),
                "HighCapacity Render must show Page 1/1 with all 15 messages.");

            // Default prompt mode keeps 12-row slice; HighCapacity prompt mode shows all 15 rows inline when budget allows.
            string defaultPrompt = DiplomaticMailbox.Render(view, null, prompt: true, reportPages: null, promptChars: 100000);
            Assert(defaultPrompt.Contains("Msg15", StringComparison.Ordinal) &&
                   defaultPrompt.Contains("Msg04", StringComparison.Ordinal) &&
                   !defaultPrompt.Contains("Msg03", StringComparison.Ordinal) &&
                   defaultPrompt.Contains("2 page(s).", StringComparison.Ordinal),
                "Default prompt mode must preserve 12-row slice and 8-row panel guide math.");
            string hiPrompt = DiplomaticMailbox.Render(view, null, prompt: true, reportPages: null, promptChars: 100000, pageSize: null, highCapacity: true);
            Assert(hiPrompt.Contains("Msg01", StringComparison.Ordinal) &&
                   hiPrompt.Contains("Msg15", StringComparison.Ordinal),
                "HighCapacity prompt mode must include all 15 messages when promptChars permits.");

            bool threw = false;
            try { _ = DiplomaticMailbox.Render(view, null, prompt: false, reportPages: null, promptChars: null, pageSize: 0); }
            catch (ArgumentOutOfRangeException) { threw = true; }
            Assert(threw, "Non-positive pageSize must throw ArgumentOutOfRangeException.");
        });

        run("SR01-SocDiplo-4: ResearchTreePanel.ResearchGroups unthrottles in explicit/HighCapacity modes and preserves default 6/8 limits", () =>
        {
            var view = BuildEra3TechView(14);

            // Default mode: pageSize=6 -> 3 pages (6 + 6 + 2); locked preview caps at 8 with "+6 more".
            var defaultPages = EnginePanelInspector.ResearchGroups(view, "era:3").ToList();
            Assert(defaultPages.Count == 3, "Default ResearchGroups must keep pageSize=6 (14 techs -> 3 pages, got " + defaultPages.Count + ").");
            Assert(defaultPages[0].Contains("entries 1–6", StringComparison.Ordinal) &&
                   defaultPages[0].Contains("; +6 more", StringComparison.Ordinal),
                "Default Era 3 p1 must show entries 1–6 and cap locked diagnostics at 8 (+6 more).");

            // Explicit pageSize=10 -> 2 pages (10 + 4).
            var explicitPages = EnginePanelInspector.ResearchGroups(view, "era:3", pageSize: 10, highCapacity: false).ToList();
            Assert(explicitPages.Count == 2 &&
                   explicitPages[0].Contains("entries 1–10", StringComparison.Ordinal) &&
                   explicitPages[1].Contains("entries 11–14", StringComparison.Ordinal),
                "Explicit pageSize=10 must split 14 techs into 1–10 and 11–14.");

            // HighCapacity mode -> 1 page containing all 14 techs and zero "+N more" locked-diagnostic truncation.
            var hiPages = EnginePanelInspector.ResearchGroups(view, "era:3", pageSize: null, highCapacity: true).ToList();
            Assert(hiPages.Count == 1 && hiPages[0].Contains("entries 1–14", StringComparison.Ordinal),
                "HighCapacity ResearchGroups must render all 14 Era 3 techs on 1 page.");
            for (int i = 1; i <= 14; i++)
            {
                string id = "Technology_Era3_Test" + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
                Assert(hiPages[0].Contains(id, StringComparison.Ordinal), "HighCapacity ResearchGroups omitted " + id);
            }
            Assert(!Regex.IsMatch(hiPages[0], @";\s*\+\d+\s+more\b", RegexOptions.CultureInvariant),
                "HighCapacity ResearchGroups must not truncate locked diagnostics with '+N more'.");

            bool threw = false;
            try { _ = EnginePanelInspector.ResearchGroups(view, "era:3", pageSize: 0).ToList(); }
            catch (ArgumentOutOfRangeException) { threw = true; }
            Assert(threw, "Non-positive research pageSize must throw ArgumentOutOfRangeException.");
        });

        run("SR01-SocDiplo-5: Owned files obey line caps, EOL consistency, zero BOM, balanced braces, and strict purity", () =>
        {
            string repo = FindRepoRoot();
            var files = new (string Rel, int MaxLines, bool RequireLf)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DiplomacyAndSocietyToolDefs.cs", 970, false),
                ("src/HumankindArena.CliHost/Panels/LateTelemetryInlineSummaries.cs", 970, true),
                ("src/HumankindArena.CliHost/Panels/DiplomaticMailbox.cs", 970, true),
                ("src/HumankindArena.CliHost/Panels/ResearchTreePanel.cs", 980, true),
                ("src/PlayerScope/PlayerRules/SurrenderSelection.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tests/SR01SocDiploTests.cs", 970, true)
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
                    entry.Rel + " must not contain UTF-8 BOM.");
                string raw = System.Text.Encoding.UTF8.GetString(bytes);
                if (entry.RequireLf)
                    Assert(!raw.Contains('\r'), entry.Rel + " must use pure LF line endings.");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= entry.MaxLines,
                    entry.Rel + " has " + lines + " lines (cap " + entry.MaxLines + ").");

                string codeOnly = StripCommentsAndStrings(raw);
                Assert(CountBraces(codeOnly) == 0, entry.Rel + " has unbalanced braces.");
                if (!entry.Rel.EndsWith("SR01SocDiploTests.cs", StringComparison.Ordinal))
                {
                    foreach (string pat in badPatterns)
                        Assert(!Regex.IsMatch(codeOnly, pat), entry.Rel + " matches forbidden strict pattern: " + pat);
                }
            }

            string mailboxSrc = ReadRepo(repo, "src/HumankindArena.CliHost/Panels/DiplomaticMailbox.cs");
            Assert(!Regex.IsMatch(mailboxSrc, @"\b(?:private|public):\s*[-+]?\d"),
                "DiplomaticMailbox.cs must never hardcode a participant thread selector (Mailbox19).");
        });

        run("SR01-SocDiplo-6 (SR01-P2-1): SurrenderSelection.Check distinguishes Edits vs Submit when no draft exists", () =>
        {
            var view = BuildSurrenderNoDraftView();

            string editsOnly = SurrenderSelection.Parse(new Dictionary<string, string>
            {
                ["op"] = "force",
                ["otherEmpireIndex"] = "1",
                ["submit"] = "false",
                ["vassalize"] = "true"
            }).Check(view);
            Assert(editsOnly != null &&
                   editsOnly.Contains("No open draft yet.", StringComparison.Ordinal) &&
                   editsOnly.Contains("no edits (omit vassalize/territories/demands)", StringComparison.Ordinal) &&
                   editsOnly.Contains("apply one edit at a time", StringComparison.Ordinal) &&
                   !editsOnly.Contains("First open your own terms with submit=false, then", StringComparison.Ordinal),
                "Edits-with-submit=false on missing draft must explain omitting edits: " + (editsOnly ?? "null"));

            string submitOnly = SurrenderSelection.Parse(new Dictionary<string, string>
            {
                ["op"] = "force",
                ["otherEmpireIndex"] = "1",
                ["submit"] = "true"
            }).Check(view);
            Assert(submitOnly != null &&
                   submitOnly.Contains("No open draft yet.", StringComparison.Ordinal) &&
                   submitOnly.Contains("submit=false", StringComparison.Ordinal) &&
                   submitOnly.Contains("submit separately", StringComparison.Ordinal) &&
                   !submitOnly.Contains("omit vassalize/territories/demands", StringComparison.Ordinal),
                "Submit-only on missing draft must explain opening with submit=false first: " + (submitOnly ?? "null"));

            string both = SurrenderSelection.Parse(new Dictionary<string, string>
            {
                ["op"] = "force",
                ["otherEmpireIndex"] = "1",
                ["submit"] = "true",
                ["vassalize"] = "true"
            }).Check(view);
            Assert(both != null &&
                   both.Contains("No open draft yet.", StringComparison.Ordinal) &&
                   both.Contains("no edits (omit vassalize/territories/demands)", StringComparison.Ordinal) &&
                   both.Contains("before editing or submitting", StringComparison.Ordinal),
                "Edits+Submit on missing draft must explain both constraints: " + (both ?? "null"));

            string openOnly = SurrenderSelection.Parse(new Dictionary<string, string>
            {
                ["op"] = "force",
                ["otherEmpireIndex"] = "1",
                ["submit"] = "false"
            }).Check(view);
            Assert(openOnly == null,
                "Opening a draft with submit=false and no edits must succeed (expected null, got " + openOnly + ").");
        });
    }

    private static EmpireCompleteHumanView BuildSurrenderNoDraftView()
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                GameId = "sr01b-surr-game",
                LoadId = "sr01b-surr-load",
                EmpireIndex = 0,
                NumberOfMajorEmpires = 4,
                Turn = 93,
                SandboxFrame = 100,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new FameStandingDto { EmpireIndex = 1, IsAlive = true }
                }
            },
            Diplomacy = new DiplomacyCompleteState
            {
                SurrenderPropositions = new List<SurrenderPropositionDto>(),
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new MajorDiplomaticRelationDto
                    {
                        OtherEmpireIndex = 1,
                        IsFullyKnown = true,
                        OtherIsAlive = true,
                        IsAtWar = true,
                        DiplomaticState = "War",
                        WarScoreStatus = "Active",
                        Conflict = new EmbassyConflictDto
                        {
                            ViewerEmpireIndex = 0,
                            PartnerEmpireIndex = 1,
                            SurrenderSlotsRead = true
                        },
                        AvailableActions = new List<DiplomaticActionOptionDto>
                        {
                            new DiplomaticActionOptionDto
                            {
                                Action = "AllowToForceOtherToSurrender",
                                IsAvailable = true,
                                CanAfford = true
                            }
                        }
                    }
                }
            }
        };
    }

    private static EmpireCompleteHumanView BuildMailboxView(int count)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                GameId = "sr01-mail-game",
                LoadId = "sr01-mail-load",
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
                MailboxLoadId = "sr01-mail-load",
                SenderEmpireIndex = 1,
                RecipientEmpireIndex = 0,
                IsPublicBroadcast = false,
                Turn = 160 + i,
                Subject = "Subj" + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture),
                Message = "Msg" + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)
            });
        }
        return view;
    }

    private static EmpireCompleteHumanView BuildEra3TechView(int count)
    {
        var all = new List<TechnologyNodeDto>();
        for (int i = 1; i <= count; i++)
        {
            all.Add(new TechnologyNodeDto
            {
                DefinitionName = "Technology_Era3_Test" + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture),
                LocalizedName = "Era3 Test Tech " + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture),
                EraIndex = 3,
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
                GameId = "sr01-tech-game",
                LoadId = "sr01-tech-load",
                EmpireIndex = 0,
                NumberOfMajorEmpires = 4,
                Turn = 180,
                SandboxFrame = 200,
                IsAlive = true
            },
            EraAndCulture = new EraAndCultureState { CurrentEraIndex = 2 },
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
            throw new InvalidOperationException("SR01-SocDiplo assertion failed: " + message);
    }
}
