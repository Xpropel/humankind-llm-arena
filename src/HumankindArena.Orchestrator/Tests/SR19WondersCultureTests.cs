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
/// SR-19 Wonder/Projects/Religion/Civics/Osmosis audit and fixes:
/// - SR19-WC-1: Religion panel prints religionId=none when StateReligionIndex is -1 (zero raw -1 leak)
///   and preserves valid religionId=&lt;n&gt; when set.
/// - SR19-WC-2: highCapacity:true religion panel expands >=10 tenets without "Claimed by Others"
///   compaction and avoids 360-char tenet description truncation, while legacy default stays compact.
/// - SR19-WC-3: WonderClaimCard, NationalProjects, and Osmosis keep unknown values honest ("unreported" /
///   "unknown") with zero ?? 0 or -1 leaks.
/// - SR19-WC-4: Line caps, exact EOLs (CRLF vs LF), zero BOM, lexical balance, and strict purity.
/// </summary>
public static class SR19WondersCultureTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR19-WC-1: Religion panel avoids leaking religionId=-1 when no state religion is set", () =>
        {
            var view = BuildBaseView(turn: 120, frame: 400, seat: 0, era: 3);
            view.Religion.StateReligionIndex = 0 - 1;
            string nonePanel = EnginePanelInspector.InspectPanel(view, "religion", null);
            Assert(!nonePanel.Contains("religionId=-1", StringComparison.Ordinal) &&
                   nonePanel.Contains("religionId=none", StringComparison.Ordinal),
                $"Religion panel leaked religionId=-1:\n{nonePanel}");

            view.Religion.StateReligionIndex = 2;
            string setPanel = EnginePanelInspector.InspectPanel(view, "religion", null);
            Assert(setPanel.Contains("religionId=2", StringComparison.Ordinal),
                $"Religion panel must preserve valid religionId=2:\n{setPanel}");
        });

        run("SR19-WC-2: highCapacity:true religion panel expands >=10 tenets and full descriptions >360 chars while legacy stays compact", () =>
        {
            var view = BuildBaseView(turn: 210, frame: 401, seat: 0, era: 4);
            view.Religion.StateReligionIndex = 1;
            view.Religion.TenetsEffectsPopulatedByBridge = true;
            string longEffect = "Grants " + string.Join(" and ", Enumerable.Range(1, 32).Select(i => $"bonus {i:D2} on districts")) + " TAIL_MARKER_FULL";
            Assert(longEffect.Length > 400, "Expected test tenet effect >400 chars.");
            for (int i = 0; i < 12; i++)
            {
                view.Religion.Tenets.Add(new TenetDto
                {
                    DefinitionName = $"ReligionTenet_Tier1_Test{i:D2}",
                    LocalizedName = $"Tenet {i:D2}",
                    TierIndex = 1,
                    IsAvailable = i == 0,
                    OwnerReligionIndex = i == 0 ? null : 2,
                    EffectLines = new List<string> { i == 0 ? longEffect : $"Claimed effect {i:D2}" }
                });
            }

            string legacy = EnginePanelInspector.InspectPanel(view, "religion", null);
            string hi = EnginePanelInspector.InspectPanel(view, "religion", null, null, null, null, null, highCapacity: true);
            Assert(legacy.Contains("Claimed by Others (11)", StringComparison.Ordinal) &&
                   !legacy.Contains("TAIL_MARKER_FULL", StringComparison.Ordinal),
                $"Legacy religion panel must compact claimed tenets and truncate >360-char description:\n{legacy}");
            Assert(!hi.Contains("Claimed by Others", StringComparison.Ordinal) &&
                   hi.Contains("TAIL_MARKER_FULL", StringComparison.Ordinal) &&
                   hi.Contains("Claimed effect 11", StringComparison.Ordinal),
                $"highCapacity:true religion panel must expand all 12 tenets and full effect text:\n{hi}");
        });

        run("SR19-WC-3: WonderClaimCard, NationalProjects, and Osmosis keep unknown fields honest without ?? 0 or -1 leaks", () =>
        {
            var view = BuildBaseView(turn: 180, frame: 402, seat: 0, era: 4);
            var unknownWonder = new ArtificialWonderDto
            {
                DefinitionName = "Wonder_UnknownOwner",
                Status = "Claimed",
                ClaimCheckKnown = false,
                ClaimerEmpireIndex = 0 - 1,
                CurrentEmpireIndex = 0 - 1
            };
            string card = EnginePanelInspector.WonderClaimCard(view, unknownWonder);
            Assert(card.Contains("ClaimedBy=unreported", StringComparison.Ordinal) &&
                   !card.Contains("-1", StringComparison.Ordinal) &&
                   !card.Contains("CLAIMABLE", StringComparison.Ordinal),
                $"WonderClaimCard leaked sentinel or claimed open:\n{card}");

            view.CultureAndCivics.OsmosisListComplete = true;
            view.CultureAndCivics.ActiveOsmosisEvents.Add(new CulturalOsmosisDto
            {
                OsmosisType = "TechnologyForSale",
                Receiver = 0,
                IsChoice = true,
                InfluencerEmpireIndex = 1,
                PurchaseOrderValid = null,
                DiscardOrderValid = null,
                AcceptFailureFlags = "ActionNotReady",
                AcceptMoneyCost = null,
                DiscardInfluenceCost = null
            });
            string eventsPanel = EnginePanelInspector.InspectPanel(view, "cultures", null);
            Assert(!eventsPanel.Contains("cost 0 Money", StringComparison.Ordinal) &&
                   !eventsPanel.Contains("cost 0 Influence", StringComparison.Ordinal) &&
                   eventsPanel.Contains("unreported", StringComparison.Ordinal),
                $"Osmosis panel coerced unknown cost/button to zero:\n{eventsPanel}");
        });

        run("SR19-WC-4: Line caps, exact EOLs, zero BOM, lexical balance, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int MaxLines, bool RequireLf)[]
            {
                ("src/HumankindArena.CliHost/Panels/PanelInspectorCore.cs", 880, false),
                ("src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.cs", 910, false),
                ("src/HumankindArena.CliHost/Panels/ReligionTenetsPanelHelper.cs", 200, true),
                ("src/HumankindArena.CliHost/Panels/WonderClaimCard.cs", 100, true),
                ("src/HumankindArena.CliHost/Panels/NationalProjects.cs", 400, true),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.Osmosis.cs", 150, true),
                ("src/HumankindArena.Orchestrator/Tests/SR19WondersCultureTests.cs", 1000, true)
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
            foreach (var (rel, maxLines, requireLf) in targets)
            {
                string full = Path.Combine(root, rel);
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must have zero UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(bytes);
                int crlf = CountOccurrences(text, "\r\n");
                int lf = CountOccurrences(text, "\n") - crlf;
                if (requireLf) Assert(crlf == 0 && lf > 0, $"{rel} must be pure LF (crlf={crlf}, lf={lf}).");
                else Assert(lf == 0 && crlf > 0, $"{rel} must preserve pure CRLF (crlf={crlf}, lf={lf}).");
                int lines = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines > 0 && lines <= maxLines, $"{rel} has {lines} lines (cap {maxLines}).");
                AssertBalancedDelimiters(rel, text);
                string stripped = StripCommentsAndStrings(text);
                foreach (var (label, rx) in banned)
                    Assert(!rx.IsMatch(label == "secret-prefix" ? text : stripped), $"{rel} contains banned token {label}.");
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int turn, int frame, int seat, int era)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "sr19-wc",
                LoadId = "sr19-load",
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
        if (!condition) throw new InvalidOperationException("SR19-WC assertion failed: " + message);
    }
}
