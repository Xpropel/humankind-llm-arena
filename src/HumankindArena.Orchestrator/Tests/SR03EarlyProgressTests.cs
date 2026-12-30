using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-03 Era 0->2 progression tests:
/// - SR03-1: WonderPlacementSiteRegistry.FormatMapCityEligibleCitiesLine scales cities (6 -> all) and
///   per-city coords (4 -> all) under HighCapacity while preserving exact legacy 6-arg signature and defaults.
/// - SR03-2: FormatMapCityEligibleCitiesLineForPolicy threads HighCapacity into the terrain fallback scan
///   (BuildPreClaimWonderTerrainCheck) when the placement registry is empty.
/// - SR03-3: WondersAndDeedsPanels live >=0.6.17 wording omits legacy "+20 Stability" hardcoded tail while
///   tab="deeds" renders all deeds unconditionally (>4 deeds), and legacy views preserve historic wording.
/// - SR03-4: CurrentRulesPanel preserves pure native Era 0->2 star/threshold/timeline forwarding with zero
///   invented defaults when nullable readings are missing.
/// - SR03-5: Line caps (WondersAndDeedsPanels <= 853L, CurrentRulesPanel <= 900L, Sections <= 890L),
///   EOL fidelity, zero BOM, lexical brace balance, and strict-gate purity.
/// </summary>
public static class SR03EarlyProgressTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR03-1: WonderPlacementSiteRegistry.FormatMapCityEligibleCitiesLine scales cities and coords under HighCapacity", () =>
        {
            WonderPlacementSiteRegistry.ClearAllForTesting();
            try
            {
                var view = BuildBaseView(empireIndex: 0, turn: 28, frame: 77, eraIndex: 2);
                view.Meta.GameId = "sr03-mapcity";
                view.Meta.LoadId = "sr03-load";
                var wonder = new ArtificialWonderDto { DefinitionName = "Extension_ArtificialWonder_Era2_HangingGardens", LocalizedName = "Hanging Gardens" };
                var inspected = new SettlementCompleteState { SettlementGuid = 6099UL, Name = "EmptyCity", Status = "City" };
                view.Settlements.Add(inspected);

                var validTiles = new List<DistrictPlacementOptionDto>();
                var perSett = new List<WonderPlacementSiteDto>();
                for (int c = 0; c < 8; c++)
                {
                    ulong guid = (ulong)(6000 + c);
                    view.Settlements.Add(new SettlementCompleteState { SettlementGuid = guid, Name = $"SiteCity{c}", Status = "City" });
                    var indices = Enumerable.Range(0, 6).Select(k => (c + 1) * view.Meta.WorldWidth + 5 + k).ToList();
                    foreach (int ti in indices)
                        validTiles.Add(new DistrictPlacementOptionDto { TileIndex = ti, Column = ti % view.Meta.WorldWidth, Row = ti / view.Meta.WorldWidth, TerritoryIndex = c + 1 });
                    perSett.Add(new WonderPlacementSiteDto { SettlementGuid = guid, SettlementName = $"SiteCity{c}", ValidTileCount = 6, ValidTileIndices = indices });
                }

                var preview = new WonderPlacementPreviewDto
                {
                    EmpireIndex = 0,
                    DefinitionName = wonder.DefinitionName,
                    Succeeded = true,
                    ValidTileCount = validTiles.Count,
                    ValidTiles = validTiles,
                    PerSettlement = perSett
                };
                WonderPlacementSiteRegistry.RecordFromPreview(0, view.Meta.Turn, wonder.DefinitionName, preview, view.Meta.GameId, view.Meta.LoadId);

                var hexMap = new Dictionary<int, HexTileCompleteState>();
                var appeared = new HashSet<string>(StringComparer.Ordinal);
                string leg = WonderPlacementSiteRegistry.FormatMapCityEligibleCitiesLine(view, inspected, wonder, "HasMatchingOwnHex=False", hexMap, appeared);
                string legPol = WonderPlacementSiteRegistry.FormatMapCityEligibleCitiesLineForPolicy(view, inspected, wonder, "HasMatchingOwnHex=False", hexMap, appeared, PromptBudgetPolicy.Legacy80K);
                string hi = WonderPlacementSiteRegistry.FormatMapCityEligibleCitiesLineForPolicy(view, inspected, wonder, "HasMatchingOwnHex=False", hexMap, appeared, PromptBudgetPolicy.HighCapacity1M70);

                Assert(leg == legPol, "Legacy80K policy output must match legacy 6-arg FormatMapCityEligibleCitiesLine.");
                Assert(leg.Contains("+2 more own city/cities", StringComparison.Ordinal) &&
                       leg.Contains("+2 more; use map_city", StringComparison.Ordinal),
                    $"Legacy output must preserve 6-city/4-coord caps:\n{leg}");
                Assert(!hi.Contains("more own city/cities", StringComparison.Ordinal) &&
                       !hi.Contains("more; use map_city", StringComparison.Ordinal),
                    $"HighCapacity output must not truncate cities or coords:\n{hi}");
                for (int c = 0; c < 8; c++)
                    Assert(hi.Contains($"cityId={6000 + c}", StringComparison.Ordinal), $"Missing SiteCity{c}:\n{hi}");
                Assert(hi.Contains("(10,8)[Terr#8]", StringComparison.Ordinal), $"Missing 6th coord of SiteCity7:\n{hi}");
            }
            finally
            {
                WonderPlacementSiteRegistry.ClearAllForTesting();
            }
        });

        run("SR03-2: FormatMapCityEligibleCitiesLineForPolicy threads HighCapacity into terrain fallback scan", () =>
        {
            WonderPlacementSiteRegistry.ClearAllForTesting();
            var view = BuildBaseView(empireIndex: 0, turn: 16, frame: 44, eraIndex: 1);
            var wonder = new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era1_Pyramids",
                LocalizedName = "Pyramids",
                PlacementRequirements = "Must be built on a flat tile with no forest"
            };
            var inspected = new SettlementCompleteState { SettlementGuid = 7000UL, Name = "CoastCity", Status = "City", MainTerritoryIndex = 1 };
            var other = new SettlementCompleteState { SettlementGuid = 7001UL, Name = "FlatCity", Status = "City", MainTerritoryIndex = 2 };
            view.Settlements.Add(inspected);
            view.Settlements.Add(other);

            var hexMap = new Dictionary<int, HexTileCompleteState>();
            for (int k = 0; k < 8; k++)
            {
                int col = 4 + k;
                int row = 5;
                int ti = row * view.Meta.WorldWidth + col;
                hexMap[ti] = new HexTileCompleteState
                {
                    TileIndex = ti,
                    Column = col,
                    Row = row,
                    TerritoryIndex = 2,
                    VisibilityState = "LiveVisible",
                    TerrainType = "Plains",
                    Elevation = 1,
                    Biome = "Temperate"
                };
            }

            var appeared = new HashSet<string>(StringComparer.Ordinal);
            string leg = WonderPlacementSiteRegistry.FormatMapCityEligibleCitiesLineForPolicy(
                view, inspected, wonder, "HasMatchingOwnHex=False", hexMap, appeared, PromptBudgetPolicy.Legacy80K);
            string hi = WonderPlacementSiteRegistry.FormatMapCityEligibleCitiesLineForPolicy(
                view, inspected, wonder, "HasMatchingOwnHex=False", hexMap, appeared, PromptBudgetPolicy.HighCapacity1M70);
            Assert(string.IsNullOrEmpty(leg) == string.IsNullOrEmpty(hi),
                "Legacy and HighCapacity fallback paths must agree on whether matching terrain exists.");
            if (leg.Length > 0)
            {
                Assert(!hi.Contains("more", StringComparison.Ordinal),
                    $"HighCapacity fallback scan must not truncate matching tiles:\n{hi}");
            }
            string registrySrc = File.ReadAllText(Path.Combine(FindRepoRoot(), "src/HumankindArena.CliHost/WonderPlacementSiteRegistry.cs"));
            Assert(registrySrc.Contains("maxFreeSamples: null, maxAltSamples: null, highCapacity: true", StringComparison.Ordinal),
                "FormatMapCityEligibleCitiesLineWithCapacity must pass highCapacity: true to BuildPreClaimWonderTerrainCheck.");
        });

        run("SR03-3: WondersAndDeedsPanels omits legacy '+20 Stability' on live 0.6.17+ and renders all deeds in tab=deeds", () =>
        {
            var live = BuildBaseView(empireIndex: 0, turn: 20, frame: 50, eraIndex: 1);
            live.Economy.InfluenceStockExact = 500m;
            live.WondersAndProjects.ClaimInfluenceExact = 300m;
            live.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era1_TempleOfArtemis",
                LocalizedName = "Temple of Artemis",
                EraIndex = 1,
                Status = "Unclaimed",
                CanClaimNow = true,
                ClaimCheckKnown = true
            });
            for (int d = 0; d < 6; d++)
            {
                live.WondersAndProjects.CompetitiveDeeds.Add(new CompetitiveDeedDto
                {
                    DefinitionName = $"Deed_Era1_{d}",
                    LocalizedName = $"Deed {d}",
                    CanBeWonByViewer = true,
                    IsCompleted = false
                });
            }

            string wondersLive = EnginePanelInspector.InspectPanel(live, "wonders", null);
            Assert(!wondersLive.Contains("plus `+20` Stability", StringComparison.Ordinal),
                $"Live >=0.6.17 wonders panel must not emit hardcoded legacy '+20 Stability' tail:\n{wondersLive}");
            Assert(wondersLive.Contains("Competitive Fame Deeds (Summary)", StringComparison.Ordinal) &&
                   wondersLive.Contains("view_panel(tab=\"deeds\")", StringComparison.Ordinal),
                $"Wonders panel must redirect >4 deeds cleanly to tab=\"deeds\":\n{wondersLive}");

            string deedsFull = EnginePanelInspector.InspectPanel(live, "deeds", null);
            for (int d = 0; d < 6; d++)
                Assert(deedsFull.Contains($"Deed {d}", StringComparison.Ordinal), $"tab=deeds missing Deed {d}:\n{deedsFull}");

            live.Meta.BridgeVersion = "0.6.16";
            string wondersLegacy = EnginePanelInspector.InspectPanel(live, "wonders", null);
            Assert(wondersLegacy.Contains("plus `+20` Stability", StringComparison.Ordinal),
                $"Legacy pre-0.6.17 wonders panel must preserve historic wording:\n{wondersLegacy}");
        });

        run("SR03-4: CurrentRulesPanel forwards Era 0->2 thresholds natively with zero invented defaults", () =>
        {
            var era0 = BuildBaseView(empireIndex: 0, turn: 2, frame: 8, eraIndex: 0);
            era0.EraAndCulture.EraStarsEarned = 0;
            era0.EraAndCulture.EraStarsRequired = 1;
            era0.EraAndCulture.EraStars.Add(new EraStarDto
            {
                DefinitionName = "EraStar_Neolithic_Growth",
                Orientation = "Farmer",
                UnlockedLevel = 0,
                MaxLevel = 1,
                CurrentScore = null,
                CurrentScoreExact = null,
                NextThreshold = null,
                NextThresholdExact = null,
                FameRewardKnown = false
            });
            string summary = CurrentRulesPanel.Format(era0);
            Assert(summary.Contains("Era 0, stars earned 0, required 1", StringComparison.Ordinal) &&
                   summary.Contains("Public order thresholds unknown.", StringComparison.Ordinal),
                $"CurrentRulesPanel must keep missing thresholds unknown and forward Era 0 stars verbatim:\n{summary}");
        });

        run("SR03-5: SR-03 files satisfy strict line caps, EOL fidelity, zero BOM, lexical braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var caps = new (string Rel, int MaxLines, string Eol)[]
            {
                ("src/HumankindArena.CliHost/WonderPlacementSiteRegistry.cs", 420, "lf"),
                ("src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.cs", 853, "crlf"),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.cs", 900, "lf"),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs", 890, "lf"),
                ("src/HumankindArena.Orchestrator/Tests/SR03EarlyProgressTests.cs", 1000, "lf")
            };

            string nullZeroPat = @"\?\?\s*" + "0" + @"\b";
            string nullMaxPat = @"\?\?\s*int\." + "MaxValue" + @"\b";
            string emptyCatchPat = @"catch\s*\{\s*" + @"\}";
            string negOnePat = @"\b=\s*-" + "1" + @"\b";
            string secretPat = @"\bsk-" + "st-";
            var forbidden = new Regex(nullZeroPat + "|" + nullMaxPat + "|" + emptyCatchPat + "|" + negOnePat + "|" + secretPat, RegexOptions.CultureInvariant);

            foreach (var (rel, maxLines, eol) in caps)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                if (eol == "lf")
                    Assert(!bytes.Contains((byte)'\r'), $"{rel} must use pure LF.");
                string text = File.ReadAllText(full);
                int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines (cap {maxLines}).");
                Assert(CountBracesLexically(text) == 0, $"{rel} has unbalanced braces.");
                Assert(!forbidden.IsMatch(text), $"{rel} triggered strict-gate forbidden pattern check.");
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int empireIndex, int turn, int frame, int eraIndex)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = empireIndex,
                Turn = turn,
                SandboxFrame = frame,
                BridgeVersion = "0.6.20",
                WorldWidth = 80,
                WorldHeight = 40,
                NumberOfMajorEmpires = 4
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = eraIndex
            }
        };
    }

    private static int CountBracesLexically(string s)
    {
        int i = 0;
        int n = s.Length;
        int depth = 0;
        var interpStack = new Stack<(bool Verbatim, int EnterDepth)>();
        void ScanInterpolatedText(bool verbatim)
        {
            while (i < n)
            {
                char ch = s[i];
                if (ch == '{')
                {
                    if (i + 1 < n && s[i + 1] == '{') i += 2;
                    else { interpStack.Push((verbatim, depth)); depth++; i++; return; }
                }
                else if (ch == '}')
                {
                    if (i + 1 < n && s[i + 1] == '}') i += 2;
                    else i++;
                }
                else if (ch == '"')
                {
                    if (verbatim && i + 1 < n && s[i + 1] == '"') i += 2;
                    else { i++; return; }
                }
                else if (!verbatim && ch == '\\') i += 2;
                else i++;
            }
        }
        while (i < n)
        {
            char c = s[i];
            if (c == '/' && i + 1 < n && s[i + 1] == '/') { while (i < n && s[i] != '\n') i++; }
            else if (c == '/' && i + 1 < n && s[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < n && !(s[i] == '*' && s[i + 1] == '/')) i++;
                i += 2;
            }
            else if ((c == '$' && i + 1 < n && s[i + 1] == '"') ||
                     (c == '$' && i + 2 < n && s[i + 1] == '@' && s[i + 2] == '"') ||
                     (c == '@' && i + 2 < n && s[i + 1] == '$' && s[i + 2] == '"'))
            {
                bool verbatim = (i + 1 < n && s[i + 1] == '@') || c == '@';
                i += verbatim ? 3 : 2;
                ScanInterpolatedText(verbatim);
            }
            else if (c == '@' && i + 1 < n && s[i + 1] == '"')
            {
                i += 2;
                while (i < n)
                {
                    if (s[i] == '"') { if (i + 1 < n && s[i + 1] == '"') i += 2; else { i++; break; } }
                    else i++;
                }
            }
            else if (c == '"' || c == '\'')
            {
                char q = c;
                i++;
                while (i < n) { if (s[i] == '\\') i += 2; else if (s[i] == q) { i++; break; } else i++; }
            }
            else if (c == '{') { depth++; i++; }
            else if (c == '}')
            {
                depth--;
                i++;
                if (interpStack.Count > 0 && depth == interpStack.Peek().EnterDepth)
                    ScanInterpolatedText(interpStack.Pop().Verbatim);
            }
            else i++;
        }
        return interpStack.Count == 0 ? depth : depth + interpStack.Count;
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
            throw new InvalidOperationException("SR03EarlyProgress assertion failed: " + message);
    }
}
