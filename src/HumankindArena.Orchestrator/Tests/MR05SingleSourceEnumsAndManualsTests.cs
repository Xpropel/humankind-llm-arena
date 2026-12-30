using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MajorRound-05 (Gamma) offline unit tests verifying:
/// 1) Single-source-of-truth ViewPanelTabs (19 tabs incl. deeds &amp; minors) == view_panel.tab schema == router allowlist
/// 2) Single-source-of-truth ManualRepository.CanonicalTopics (7 chapters) == read_manual.topic schema == manuals/*.md
/// 3) DynamicSchemaEnumAudit-37.{json,csv} covers EVERY live PropEnum( call site in Tools/Catalog/*.cs
/// 4) manuals/00..06 stay &lt;= 807 chars per line and manuals/06 documents live-rules.json, tech-tree.json,
///    AirportSpawnSites, ExtraBuiltCityAirports, DynamicActionSchemaPersonalizer, ZeroRenderBattleAckShim &amp; 153-&gt;154
/// 5) Split files stay &lt;= 550 lines, C# 7.3 compatible, and free of LocalEmpire / EffectMapper
/// </summary>
public static class MR05SingleSourceEnumsAndManualsTests
{
    private static readonly HashSet<string> AllowedCategories = new(StringComparer.Ordinal)
    {
        "DynamicMilitary",
        "DynamicEconomyDiplomacy",
        "DynamicAffinity",
        "StaticMetaSingleSource",
        "StaticCanonicalDefinition"
    };

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate repo root from AppContext.BaseDirectory.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static string[] ReadSchemaEnum(string toolName, string paramName)
    {
        var spec = TurnToolCatalog.AllSpecs[toolName];
        var schema = JsonSerializer.SerializeToElement(spec.OpenAiDefinition);
        return schema
            .GetProperty("function")
            .GetProperty("parameters")
            .GetProperty("properties")
            .GetProperty(paramName)
            .GetProperty("enum")
            .EnumerateArray()
            .Select(e => e.GetString() ?? string.Empty)
            .ToArray();
    }

    private static List<string> ParseCsvLine(string line)
    {
        var fields = new List<string>();
        var cur = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < line.Length; i++)
        {
            char ch = line[i];
            if (inQuotes)
            {
                if (ch == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    cur.Append('"');
                    i++;
                }
                else if (ch == '"')
                {
                    inQuotes = false;
                }
                else
                {
                    cur.Append(ch);
                }
            }
            else if (ch == '"')
            {
                inQuotes = true;
            }
            else if (ch == ',')
            {
                fields.Add(cur.ToString());
                cur.Clear();
            }
            else
            {
                cur.Append(ch);
            }
        }
        fields.Add(cur.ToString());
        return fields;
    }

    private static string StripComments(string source)
    {
        string noBlock = Regex.Replace(source, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        return Regex.Replace(noBlock, @"//.*", string.Empty);
    }

    public static void Register(Action<string, Action> run)
    {
        run("MR05-Gamma-1: ViewPanelTabs (19 incl. deeds & minors) matches view_panel.tab schema and router allowlist", () =>
        {
            string[] canonical = EnginePanelInspector.ViewPanelTabs;
            Assert(canonical.Length == 19, $"Expected 19 ViewPanelTabs, got {canonical.Length}.");
            Assert(canonical.Distinct(StringComparer.Ordinal).Count() == 19, "ViewPanelTabs must contain unique entries.");
            Assert(canonical.Contains("deeds", StringComparer.Ordinal), "ViewPanelTabs must include 'deeds'.");
            Assert(canonical.Contains("minors", StringComparer.Ordinal), "ViewPanelTabs must include 'minors'.");

            string[] schemaTabs = ReadSchemaEnum("view_panel", "tab");
            Assert(schemaTabs.SequenceEqual(canonical, StringComparer.Ordinal),
                $"view_panel.tab schema drifted from ViewPanelTabs. Schema=[{string.Join(",", schemaTabs)}]");

            var view = new EmpireCompleteHumanView();
            string unknown = EnginePanelInspector.InspectPanel(view, "no_such_tab_mr05", null);
            string expectedAllowlist = string.Join(", ", canonical.Select(t => $"`{t}`"));
            Assert(unknown.Contains($"Valid tabs: {expectedAllowlist}.", StringComparison.Ordinal),
                $"Router unknown-tab message drifted from ViewPanelTabs:\n{unknown}");
        });

        run("MR05-Gamma-2: ManualRepository.CanonicalTopics (7) matches read_manual.topic schema and manuals/*.md", () =>
        {
            string root = FindRepoRoot();
            string[] canonical = ManualRepository.CanonicalTopics;
            Assert(canonical.Length == 7, $"Expected 7 CanonicalTopics, got {canonical.Length}.");
            Assert(canonical.Distinct(StringComparer.Ordinal).Count() == 7, "CanonicalTopics must be unique.");

            string[] schemaTopics = ReadSchemaEnum("read_manual", "topic");
            Assert(schemaTopics.SequenceEqual(canonical, StringComparer.Ordinal),
                $"read_manual.topic schema drifted from CanonicalTopics. Schema=[{string.Join(",", schemaTopics)}]");

            string manualsDir = Path.Combine(root, "manuals");
            string[] actualFiles = Directory.GetFiles(manualsDir, "*.md")
                .Select(Path.GetFileNameWithoutExtension)
                .Where(n => !string.IsNullOrEmpty(n))
                .Select(n => n!)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            Assert(actualFiles.SequenceEqual(canonical, StringComparer.Ordinal),
                $"manuals/*.md [{string.Join(",", actualFiles)}] != CanonicalTopics [{string.Join(",", canonical)}]");
        });

        run("MR05-Gamma-3: map_pins single-source constants match map_pins schema enum", () =>
        {
            string[] typeSchema = ReadSchemaEnum("map_pins", "type");
            Assert(typeSchema.SequenceEqual(TurnToolCatalog.MapPinTypes, StringComparer.Ordinal),
                "map_pins.type schema drifted from TurnToolCatalog.MapPinTypes.");
            string[] terrainSchema = ReadSchemaEnum("map_pins", "terrainClass");
            Assert(terrainSchema.SequenceEqual(TurnToolCatalog.MapPinTerrainClasses, StringComparer.Ordinal),
                "map_pins.terrainClass schema drifted from TurnToolCatalog.MapPinTerrainClasses.");
        });

        run("MR05-Gamma-4: DynamicSchemaEnumAudit-37.{json,csv} covers every live PropEnum call site in Tools/Catalog", () =>
        {
            string root = FindRepoRoot();
            string catalogDir = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Catalog");
            var actualSites = new HashSet<string>(StringComparer.Ordinal);
            foreach (string file in Directory.GetFiles(catalogDir, "*.cs").OrderBy(f => f, StringComparer.Ordinal))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                string[] lines = File.ReadAllLines(file, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].Contains("PropEnum(", StringComparison.Ordinal) &&
                        !lines[i].Contains("private static Dictionary<string, object> PropEnum(", StringComparison.Ordinal))
                    {
                        actualSites.Add($"{rel}:{i + 1}");
                    }
                }
            }

            string jsonPath = Path.Combine(root, "docs", "DynamicSchemaEnumAudit-37.json");
            string csvPath = Path.Combine(root, "docs", "DynamicSchemaEnumAudit-37.csv");
            Assert(File.Exists(jsonPath), $"Missing {jsonPath}");
            Assert(File.Exists(csvPath), $"Missing {csvPath}");

            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath, Encoding.UTF8));
            int declaredTotal = doc.RootElement.GetProperty("totalPropEnumCallSites").GetInt32();
            var jsonEntries = doc.RootElement.GetProperty("entries").EnumerateArray().ToList();
            Assert(declaredTotal == jsonEntries.Count, "totalPropEnumCallSites must match entries.Length.");

            var jsonKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in jsonEntries)
            {
                string file = entry.GetProperty("file").GetString() ?? string.Empty;
                int line = entry.GetProperty("line").GetInt32();
                string tool = entry.GetProperty("tool").GetString() ?? string.Empty;
                string param = entry.GetProperty("parameter").GetString() ?? string.Empty;
                string cat = entry.GetProperty("category").GetString() ?? string.Empty;
                string nativeSrc = entry.GetProperty("nativeSource").GetString() ?? string.Empty;
                string narrowing = entry.GetProperty("dynamicNarrowingMethod").GetString() ?? string.Empty;
                string fow = entry.GetProperty("fowSafetyNote").GetString() ?? string.Empty;
                Assert(!string.IsNullOrWhiteSpace(tool) && !string.IsNullOrWhiteSpace(param),
                    $"Audit entry {file}:{line} missing tool/parameter.");
                Assert(AllowedCategories.Contains(cat), $"Audit entry {file}:{line} has invalid category '{cat}'.");
                Assert(!string.IsNullOrWhiteSpace(nativeSrc) && !string.IsNullOrWhiteSpace(narrowing) && !string.IsNullOrWhiteSpace(fow),
                    $"Audit entry {file}:{line} missing required metadata.");
                Assert(jsonKeys.Add($"{file}:{line}"), $"Duplicate audit entry {file}:{line}.");
            }

            var missing = actualSites.Except(jsonKeys, StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var stale = jsonKeys.Except(actualSites, StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();
            Assert(missing.Count == 0 && stale.Count == 0,
                $"PropEnum audit drift! Missing=[{string.Join(", ", missing)}], Stale=[{string.Join(", ", stale)}]");

            string[] csvLines = File.ReadAllLines(csvPath, Encoding.UTF8)
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .ToArray();
            Assert(csvLines.Length == jsonEntries.Count + 1,
                $"CSV row count mismatch: expected {jsonEntries.Count + 1} incl. header, got {csvLines.Length}.");
            var header = ParseCsvLine(csvLines[0]);
            Assert(header.SequenceEqual(new[]
            {
                "file", "line", "tool", "parameter", "category", "nativeSource",
                "staticTemplateKeptForCompat", "dynamicNarrowingMethod", "fowSafetyNote"
            }, StringComparer.Ordinal), "CSV header mismatch.");

            var csvKeys = new HashSet<string>(StringComparer.Ordinal);
            for (int r = 1; r < csvLines.Length; r++)
            {
                var cols = ParseCsvLine(csvLines[r]);
                Assert(cols.Count == 9, $"CSV line {r + 1} expected 9 columns, got {cols.Count}.");
                Assert(AllowedCategories.Contains(cols[4]), $"CSV line {r + 1} invalid category '{cols[4]}'.");
                Assert(csvKeys.Add($"{cols[0]}:{cols[1]}"), $"Duplicate CSV entry {cols[0]}:{cols[1]}.");
            }
            Assert(csvKeys.SetEquals(jsonKeys), "CSV and JSON audit keys must match exactly.");
        });

        run("MR05-Gamma-5: manuals/00..06 stay <= 807 chars and manuals/06 closes MR04 P2-3", () =>
        {
            string root = FindRepoRoot();
            string manualsDir = Path.Combine(root, "manuals");
            for (int i = 0; i <= 6; i++)
            {
                var matches = Directory.GetFiles(manualsDir, $"0{i}_*.md");
                Assert(matches.Length == 1, $"Expected exactly one manual file matching 0{i}_*.md.");
                string[] lines = File.ReadAllLines(matches[0], Encoding.UTF8);
                for (int ln = 0; ln < lines.Length; ln++)
                {
                    Assert(lines[ln].Length <= 807,
                        $"{Path.GetFileName(matches[0])}:{ln + 1} is {lines[ln].Length} chars (max 807).");
                }
            }

            string m06 = File.ReadAllText(Path.Combine(manualsDir, "06_action_tools_and_protocol_reference.md"), Encoding.UTF8);
            foreach (string token in new[]
            {
                "live-rules.json",
                "tech-tree.json",
                "AirportSpawnSites",
                "ExtraBuiltCityAirports",
                "DynamicActionSchemaPersonalizer",
                "ZeroRenderBattleAckShim",
                "153->154",
                "MR04",
                "MR05"
            })
            {
                Assert(m06.Contains(token, StringComparison.Ordinal), $"manuals/06 missing token: {token}");
            }
        });

        run("MR05-Gamma-6: Newly split files stay <= 550 lines, C# 7.3 compatible, and zero LocalEmpire/EffectMapper", () =>
        {
            string root = FindRepoRoot();
            string[] splitFiles =
            {
                "src/HumankindArena.Contracts/ProgressionAndSocietyModels.cs",
                "src/HumankindArena.Contracts/ProgressionAndSocietyModels.ReligionWondersEvents.cs",
                "src/HumankindLLMBridge/SandboxWondersL1Access.cs",
                "src/HumankindLLMBridge/SandboxWondersL1Access.Wonders.cs"
            };
            foreach (string rel in splitFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Split file missing: {rel}");
                int lineCount = File.ReadAllLines(full, Encoding.UTF8).Length;
                Assert(lineCount > 0 && lineCount <= 550, $"{rel} has {lineCount} lines (must be <= 550).");
                string code = StripComments(File.ReadAllText(full, Encoding.UTF8));
                Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal), $"{rel} must not reference LocalEmpire.");
                Assert(!code.Contains("EffectMapper", StringComparison.Ordinal), $"{rel} must not reference EffectMapper.");
                Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\bnew\(\)") &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{") &&
                       !code.Contains("^1", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\busing\s+var\b") &&
                       !Regex.IsMatch(code, @"^\s*namespace\s+[A-Za-z0-9_.]+\s*;", RegexOptions.Multiline),
                    $"{rel} must stay strictly C# 7.3 compatible.");
            }
        });
    }
}
