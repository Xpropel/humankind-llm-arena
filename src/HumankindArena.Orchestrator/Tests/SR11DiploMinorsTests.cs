using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-11 Diplomacy Part B (SR09-BF#1: city-less NoCity minor carrying legacy patronage/treaty rows):
/// - SR11-DiploMinors-1: Reproduces live SR09 minorId=7 ("Rebels from the Brazilians", NoCity,
///   MyPatronageStock=236, Applied=2, EnactedTreaties=[OpenContact, TradingCharter, ProfitSharing],
///   9 treaty quotes 129/259/1035 Inf); verifies [Historical/Inactive — NoCity] annotation, suppressed
///   Influence costs, no Active treaties / lifecycle header noise, and preserved IsCitylessRebelMinor pin.
/// - SR11-DiploMinors-2: Mixed/non-uniform NoCity treaty flags and LiveTreatyQuotes=false still suppress
///   Influence costs without hiding combat-only state.
/// - SR11-DiploMinors-3: Embedded diplomacy header/compact summary annotate legacy NoCity minors cleanly,
///   while city-owning minors, camp-request minors, and zero-treaty cityless rebels remain unchanged.
/// - SR11-DiploMinors-4: Owned SR-11 files obey line caps, pure LF, zero BOM, balanced delimiters, and strict purity.
/// </summary>
public static class SR11DiploMinorsTests
{
    private static EmpireCompleteHumanView BuildBaseView(int turn = 297) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = "0.6.20",
            GameId = "sr11-bf1-g",
            LoadId = "sr11-bf1-l",
            EmpireIndex = 0,
            NumberOfMajorEmpires = 4,
            Turn = turn,
            SandboxFrame = 780,
            IsAlive = true
        },
        Economy = new EconomyAndResourcesState
        {
            InfluenceStock = 1500f,
            InfluenceStockExact = 1500m
        },
        Diplomacy = new DiplomacyCompleteState
        {
            KnownMinorFactions = new List<MinorFactionRelationDto>()
        }
    };

    private static MinorFactionRelationDto BuildSr09LegacyNoCityMinor() => new()
    {
        MinorEmpireIndex = 7,
        Name = "Rebels from the Brazilians",
        IsPeaceful = false,
        Status = "Young",
        EraIndex = 5,
        RemainingLifeTurns = 0f,
        RemainingLifeTurnsExact = 0m,
        MyPatronageStock = 236f,
        MyPatronageStockExact = 236m,
        TotalPatronage = 236f,
        TotalPatronageExact = 236m,
        PatronageLevelApplied = 2,
        PatronageLevelForScore = 2,
        CurrentPermission = "OpenContact",
        PatronizeFailures = "NoCity",
        EnactedTreatiesKnown = true,
        EnactedTreatiesCount = 3,
        EnactedTreaties = new List<string> { "OpenContact", "TradingCharter", "ProfitSharing" },
        LiveTreatyQuotes = true,
        TerritoryIndices = new List<int>(),
        CampRequests = new List<CampRequestDto>(),
        EnactTreatyFailures = new List<string>
        {
            "OpenContact=NoCity", "TradingCharter=NoCity", "MercenaryCharter=NoCity",
            "ScienceCollaboration=NoCity", "ProfitSharing=NoCity", "PrivilegedContract=NoCity",
            "CulturalExchange=NoCity", "Puppet=NoCity", "Assimilate=NoCity"
        },
        EnactTreatyCosts = new List<float?> { 129f, 259f, 259f, 259f, 518f, 518f, 518f, 1035f, 1035f },
        EnactTreatyCostsExact = new List<decimal?> { 129m, 259m, 259m, 259m, 518m, 518m, 518m, 1035m, 1035m }
    };

    public static void Register(Action<string, Action> run)
    {
        run("SR11-DiploMinors-1: Legacy NoCity minorId=7 annotates historical data and suppresses Influence costs in minors panel", () =>
        {
            var view = BuildBaseView();
            var rebel = BuildSr09LegacyNoCityMinor();
            view.Diplomacy.KnownMinorFactions.Add(rebel);

            // Preserve DeepR13D-1 pin: IsCitylessRebelMinor stays false when EnactedTreaties is non-empty.
            Assert(!EnginePanelInspector.IsCitylessRebelMinor(rebel),
                "IsCitylessRebelMinor must stay false when legacy EnactedTreaties is non-empty (DeepR13D-1 pin).");
            Assert(EnginePanelInspector.IsNoCityLegacyBlockedMinor(rebel),
                "IsNoCityLegacyBlockedMinor must classify city-less NoCity minor carrying legacy treaties.");

            string panel = EnginePanelInspector.FormatMinorsOnlyPanel(view);
            Assert(panel.Contains("Current Actionability: NONE — NoCity", StringComparison.Ordinal) &&
                   panel.Contains("new patronage/treaty orders unavailable", StringComparison.Ordinal) &&
                   panel.Contains("Surviving Native Stock & Treaties (retained verbatim; engine validity not overridden)**: MyPatronageStock=`236`, PatronageLevelApplied=`2`, AllEmpiresPool=`236`, ActiveTreaties=[OpenContact, TradingCharter, ProfitSharing]", StringComparison.Ordinal) &&
                   panel.Contains("NewEnactTreaties=[All 9 new enactments blocked: flags=`NoCity` — costs suppressed (NoCity); existing native treaties preserved below]", StringComparison.Ordinal),
                "Minors panel must list actionability first and retain surviving NoCity stock/treaties verbatim:\n" + panel);

            foreach (string forbidden in new[]
                     {
                         "[Historical/Inactive", "legacy data (inactive)", "combat-only", "cost=`129`", "cost=`259`", "cost=`1035`",
                         "YourInfluenceStock", "Independent Peoples Lifecycle",
                         "Status=`Young`", "RemainingLife=`0`"
                     })
            {
                Assert(!panel.Contains(forbidden, StringComparison.Ordinal),
                    "Minors panel must suppress '" + forbidden + "' for NoCity minor:\n" + panel);
            }
        });

        run("SR11-DiploMinors-2: Mixed NoCity treaty flags and unquoted frames still suppress actionable costs", () =>
        {
            var mixed = BuildSr09LegacyNoCityMinor();
            mixed.PatronizeFailures = "NoCity, NotVisible";
            mixed.EnactTreatyFailures[1] = "TradingCharter=NoCity,NotEnoughInfluence";
            mixed.EnactTreatyFailures[8] = "Assimilate=None";

            string mixedDetail = EnginePanelInspector.FormatMinorPatronagePanelDetail(mixed, 1500f, 1500m);
            Assert(mixedDetail.Contains("Current Actionability: NONE — NoCity", StringComparison.Ordinal) &&
                   mixedDetail.Contains("NewEnactTreaties=[Blocked by NoCity — costs suppressed; 9 new enactments unavailable]", StringComparison.Ordinal) &&
                   !mixedDetail.Contains("cost=", StringComparison.Ordinal) &&
                   !mixedDetail.Contains("1035", StringComparison.Ordinal),
                "Mixed NoCity treaty failures must suppress costs:\n" + mixedDetail);

            var unquoted = BuildSr09LegacyNoCityMinor();
            unquoted.LiveTreatyQuotes = false;
            string unquotedDetail = EnginePanelInspector.FormatMinorPatronagePanelDetail(unquoted, 1500f, 1500m);
            Assert(unquotedDetail.Contains("Current Actionability: NONE — NoCity", StringComparison.Ordinal) &&
                   unquotedDetail.Contains("costs suppressed", StringComparison.Ordinal) &&
                   !unquotedDetail.Contains("cost=", StringComparison.Ordinal),
                "Unquoted NoCity frame must still suppress costs:\n" + unquotedDetail);
        });

        run("SR11-DiploMinors-3: Embedded diplomacy header/summary update cleanly without disturbing settled or zero-treaty minors", () =>
        {
            var legacy = BuildSr09LegacyNoCityMinor();
            var embView = BuildBaseView();
            embView.Diplomacy.KnownMinorFactions.Add(legacy);
            string embHeader = EnginePanelInspector.FormatEmbeddedDiplomacyMinorHeaderLine(legacy);
            string embPanel = EnginePanelInspector.InspectPanel(embView, "diplomacy", null);
            Assert(embHeader.Contains("Actionability=`NONE (NoCity — new patronage/treaty orders unavailable)`", StringComparison.Ordinal) &&
                   !embHeader.Contains("MyPatronageStock=", StringComparison.Ordinal) &&
                   embPanel.Contains("Actionability=`NONE (NoCity — new orders blocked)`", StringComparison.Ordinal) &&
                   embPanel.Contains("ActiveTreaties=[OpenContact, TradingCharter, ProfitSharing]", StringComparison.Ordinal) &&
                   !embPanel.Contains("[Historical/Inactive", StringComparison.Ordinal) &&
                   !embPanel.Contains("cost=`129`", StringComparison.Ordinal) &&
                   !embPanel.Contains("cost=`1035`", StringComparison.Ordinal),
                "Embedded diplomacy panel/header mismatch:\n" + embHeader + "\n" + embPanel);

            // City-owning minor or minor with CampRequests must NOT be reclassified.
            var withTerr = BuildSr09LegacyNoCityMinor();
            withTerr.TerritoryIndices.Add(14);
            var withCamp = BuildSr09LegacyNoCityMinor();
            withCamp.CampRequests.Add(new CampRequestDto { MinorEmpireIndex = 7, ArmyGuid = 55UL });
            var zeroTreaty = BuildSr09LegacyNoCityMinor();
            zeroTreaty.EnactedTreaties.Clear();
            zeroTreaty.EnactedTreatiesCount = 0;

            Assert(!EnginePanelInspector.IsNoCityLegacyBlockedMinor(withTerr) &&
                   !EnginePanelInspector.IsNoCityLegacyBlockedMinor(withCamp) &&
                   EnginePanelInspector.IsCitylessRebelMinor(zeroTreaty) &&
                   !EnginePanelInspector.IsNoCityLegacyBlockedMinor(zeroTreaty),
                "Classification boundaries for territories, camp requests, and zero-treaty rebels must hold.");

            string zeroDetail = EnginePanelInspector.FormatMinorPatronagePanelDetail(zeroTreaty, 1500f, 1500m);
            Assert(zeroDetail.Contains("EnactTreaties=[All 9 treaties blocked: flags=`NoCity`]", StringComparison.Ordinal) &&
                   !zeroDetail.Contains("costs suppressed", StringComparison.Ordinal),
                "Zero-treaty cityless rebel wording must stay verbatim:\n" + zeroDetail);
        });

        run("SR11-DiploMinors-4: Owned SR-11 files obey line caps, pure LF, zero BOM, balanced delimiters, and strict purity", () =>
        {
            string repo = FindRepoRoot();
            var files = new (string Rel, int MaxLines, bool CheckHygiene)[]
            {
                ("src/HumankindArena.CliHost/Panels/DiplomacyPanel.Compact.cs", 970, true),
                ("src/HumankindArena.Orchestrator/Tests/SR11DiploMinorsTests.cs", 1000, false)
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
                Assert(!Regex.IsMatch(code, @"(?<![=!<>])=\s*-1\b"), entry.Rel + " must not use = -1.");
                Assert(!Regex.IsMatch(noComments, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}"), entry.Rel + " must not contain empty catch.");
                Assert(!Regex.IsMatch(noComments, @"\.GetValueOrDefault\(\s*\)"), entry.Rel + " must not call zero-arg GetValueOrDefault().");
                if (entry.CheckHygiene)
                {
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        entry.Rel + " must not reference LocalEmpire or EffectMapper.");
                }
            }
        });
    }

    private static string StripCommentsAndStrings(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0, n = source.Length;
        while (i < n)
        {
            if (i + 1 < n && source[i] == '/' && source[i + 1] == '/')
                while (i < n && source[i] != '\n') i++;
            else if (i + 1 < n && source[i] == '/' && source[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/')) i++;
                i = Math.Min(n, i + 2);
            }
            else if (source[i] == '"' || (source[i] == '$' && i + 1 < n && source[i + 1] == '"'))
            {
                bool interp = source[i] == '$';
                i += interp ? 2 : 1;
                while (i < n)
                {
                    if (source[i] == '\\') i += 2;
                    else if (interp && source[i] == '{' && i + 1 < n && source[i + 1] != '{')
                    {
                        sb.Append('(');
                        int depth = 1;
                        i++;
                        while (i < n && depth > 0)
                        {
                            if (source[i] == '{') { depth++; sb.Append('{'); }
                            else if (source[i] == '}') { depth--; sb.Append(depth > 0 ? '}' : ')'); }
                            else sb.Append(source[i]);
                            i++;
                        }
                    }
                    else if (source[i] == '"') { i++; break; }
                    else i++;
                }
            }
            else if (source[i] == '\'')
            {
                i++;
                while (i < n)
                {
                    if (source[i] == '\\') i += 2;
                    else if (source[i] == '\'') { i++; break; }
                    else i++;
                }
            }
            else sb.Append(source[i++]);
        }
        return sb.ToString();
    }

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
            throw new InvalidOperationException("SR11-DiploMinors assertion failed: " + message);
    }
}
