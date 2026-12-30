using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-01 Era 0->2 progression, HighCapacity panel scaling, zero-invented-default curiosity/neolithic checks,
/// and strict purity verification for AffinityChoicePanel, NationalProjects, Batch3SpawnAndCultureRendering,
/// and owned Era/Meta/Culture/EndGame/Affinity extractors.
/// </summary>
public static class SR01EarlyProgressTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR01-1: AffinityChoicePanel scales cleanly under HighCapacity while preserving legacy bounded limits", () =>
        {
            Assert(AffinityChoicePanel.ResolveTargetLimit(null, 8) == 8, "Null policy must preserve legacy limit.");
            Assert(AffinityChoicePanel.ResolveTargetLimit(PromptBudgetPolicy.Legacy80K, 8) == 8, "Legacy80K must preserve legacy limit.");
            Assert(AffinityChoicePanel.ResolveTargetLimit(PromptBudgetPolicy.HighCapacity1M70, 8) == int.MaxValue, "HighCapacity1M70 must uncap target limit.");

            var view = BuildBuilderAffinityView(cityCount: 10);
            string legacyRender = AffinityChoicePanel.Render(view, 4);
            string legacyPolicyRender = AffinityChoicePanel.RenderForPolicy(view, PromptBudgetPolicy.Legacy80K, 4);
            Assert(legacyRender == legacyPolicyRender, "Legacy80K policy render must match legacy bounded Render byte-for-byte.");
            Assert(legacyRender.Contains("6 more in view_panel(tab=cultures)", StringComparison.Ordinal),
                $"Legacy bounded render must report 6 omitted targets:\n{legacyRender}");
            Assert(legacyRender.Contains("ready 10/10", StringComparison.Ordinal),
                $"Legacy render must still report total ready count:\n{legacyRender}");

            string hiRender = AffinityChoicePanel.RenderForPolicy(view, PromptBudgetPolicy.HighCapacity1M70, 4);
            string hiOverview = AffinityChoicePanel.OverviewForPolicy(view, PromptBudgetPolicy.HighCapacity1M70, 4);
            string maxRender = AffinityChoicePanel.Render(view, int.MaxValue);
            Assert(hiRender == hiOverview && hiRender == maxRender, "HighCapacity Overview/Render must match int.MaxValue render.");
            Assert(!hiRender.Contains("more in view_panel(tab=cultures)", StringComparison.Ordinal),
                $"HighCapacity render must not truncate targets:\n{hiRender}");
            for (int i = 0; i < 10; i++)
            {
                string expected = $"cityId={101 + i}";
                Assert(hiRender.Contains(expected, StringComparison.Ordinal),
                    $"HighCapacity render missing {expected}:\n{hiRender}");
            }

            string clamped = AffinityChoicePanel.Render(view, -5);
            Assert(clamped.Contains("10 more in view_panel(tab=cultures)", StringComparison.Ordinal) &&
                   !clamped.Contains("cityId=", StringComparison.Ordinal),
                $"Negative limit must clamp safely to zero shown rows:\n{clamped}");

            var expView = BuildExpansionistSitesView(siteCount: 5);
            string expLegacy = AffinityChoicePanel.Render(expView, 2);
            Assert(expLegacy.Contains("and 3 more", StringComparison.Ordinal),
                $"Bounded Expansionist render must show overflow count:\n{expLegacy}");
            string expHi = AffinityChoicePanel.RenderForPolicy(expView, PromptBudgetPolicy.HighCapacity1M70, 2);
            Assert(!expHi.Contains("and 3 more", StringComparison.Ordinal) && !expHi.Contains(" more", StringComparison.Ordinal),
                $"HighCapacity Expansionist render must show all visible centers:\n{expHi}");
            for (int i = 0; i < 5; i++)
            {
                string expectedSite = $"T#{10 + i} ({2 + i},3)";
                Assert(expHi.Contains(expectedSite, StringComparison.Ordinal),
                    $"HighCapacity Expansionist render missing {expectedSite}:\n{expHi}");
            }
        });

        run("SR01-2: NationalProjects removes full-panel/HighCapacity buildable city truncation while keeping legacy compact cap", () =>
        {
            var view = BuildNationalProjectView(buildableCount: 9, blockedCount: 1);
            var miOverview = typeof(EnginePanelInspector).GetMethod("NationalProjectsOverview", BindingFlags.NonPublic | BindingFlags.Static);
            var miForPolicy = typeof(EnginePanelInspector).GetMethod("NationalProjectsOverviewForPolicy", BindingFlags.NonPublic | BindingFlags.Static);
            var miWithLimit = typeof(EnginePanelInspector).GetMethod("NationalProjectsOverviewWithLimit", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(miOverview != null && miForPolicy != null && miWithLimit != null,
                "Expected NationalProjectsOverview, NationalProjectsOverviewForPolicy, and NationalProjectsOverviewWithLimit.");

            string legacyCompact = (string)miOverview!.Invoke(null, new object[] { view, true })!;
            string legacyPolicyCompact = (string)miForPolicy!.Invoke(null, new object[] { view, true, PromptBudgetPolicy.Legacy80K })!;
            Assert(legacyCompact == legacyPolicyCompact, "Legacy80K compact overview must match legacy NationalProjectsOverview(view, true).");
            Assert(legacyCompact.Contains(", +3 more", StringComparison.Ordinal) &&
                   legacyCompact.Contains("Blocked: 1 city [NoValidTileInRegion]", StringComparison.Ordinal),
                $"Legacy compact overview must keep 6-city cap with overflow indicator:\n{legacyCompact}");

            string fullOverview = (string)miOverview.Invoke(null, new object[] { view, false })!;
            string hiCompact = (string)miForPolicy.Invoke(null, new object[] { view, true, PromptBudgetPolicy.HighCapacity1M70 })!;
            string customLimit = (string)miWithLimit!.Invoke(null, new object[] { view, true, 3 })!;
            Assert(customLimit.Contains(", +6 more", StringComparison.Ordinal),
                $"Explicit limit 3 must show +6 more:\n{customLimit}");

            Assert(!fullOverview.Contains("more", StringComparison.Ordinal) &&
                   !hiCompact.Contains("more", StringComparison.Ordinal),
                $"Full panel and HighCapacity compact overview must not truncate buildable cities:\nFULL={fullOverview}\nHI={hiCompact}");
            for (int i = 0; i < 9; i++)
            {
                string token = $"\"ProjCity{i}\"(6350)";
                Assert(fullOverview.Contains(token, StringComparison.Ordinal), $"Full overview missing {token}:\n{fullOverview}");
                Assert(hiCompact.Contains(token, StringComparison.Ordinal), $"HighCapacity compact overview missing {token}:\n{hiCompact}");
            }

            string wondersPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(!wondersPanel.Contains("+3 more", StringComparison.Ordinal) &&
                   wondersPanel.Contains("\"ProjCity8\"(6350)", StringComparison.Ordinal),
                $"Full wonders panel must show all 9 buildable cities:\n{wondersPanel}");
        });

        run("SR01-3: Batch3SpawnAndCultureRendering scales UnitSpawnSlots under HighCapacity without breaking reflection", () =>
        {
            var view = BuildBaseView(empireIndex: 1, turn: 12, frame: 30, eraIndex: 1);
            var city = new SettlementCompleteState
            {
                SettlementGuid = 3001UL,
                Name = "Spawnton",
                Status = "City",
                UnitSpawnSlots = Enumerable.Range(0, 7).Select(i => new UnitSpawnSlotDto
                {
                    UnitSpawnType = $"Type{i}",
                    HasSpawnPoint = true,
                    TileIndex = 20 + i,
                    Column = 4 + i,
                    Row = 2,
                    CanSelectNow = i == 6
                }).ToList()
            };

            // Must stay uniquely discoverable with exact 2-arg signature for Round20 reflection tests.
            var miLegacy = typeof(EnginePanelInspector).GetMethod("FormatUnitSpawnSlotPanelLines", BindingFlags.NonPublic | BindingFlags.Static);
            var miForPolicy = typeof(EnginePanelInspector).GetMethod("FormatUnitSpawnSlotPanelLinesForPolicy", BindingFlags.NonPublic | BindingFlags.Static);
            var miWithLimit = typeof(EnginePanelInspector).GetMethod("FormatUnitSpawnSlotPanelLinesWithLimit", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(miLegacy != null && miForPolicy != null && miWithLimit != null,
                "Expected FormatUnitSpawnSlotPanelLines, FormatUnitSpawnSlotPanelLinesForPolicy, and FormatUnitSpawnSlotPanelLinesWithLimit.");

            string legacyOut = string.Join("\n", (List<string>)miLegacy!.Invoke(null, new object[] { view, city })!);
            string legacyPolicyOut = string.Join("\n", (List<string>)miForPolicy!.Invoke(null, new object[] { view, city, PromptBudgetPolicy.Legacy80K })!);
            Assert(legacyOut == legacyPolicyOut, "Legacy80K policy output must match legacy FormatUnitSpawnSlotPanelLines.");
            Assert(legacyOut.Contains("(+3 more; use map_city(cityId=3001))", StringComparison.Ordinal),
                $"Legacy spawn slot output must show 4 rows + (+3 more):\n{legacyOut}");

            string hiOut = string.Join("\n", (List<string>)miForPolicy.Invoke(null, new object[] { view, city, PromptBudgetPolicy.HighCapacity1M70 })!);
            string maxOut = string.Join("\n", (List<string>)miWithLimit!.Invoke(null, new object[] { view, city, int.MaxValue })!);
            string limit2Out = string.Join("\n", (List<string>)miWithLimit.Invoke(null, new object[] { view, city, 2 })!);
            Assert(hiOut == maxOut, "HighCapacity spawn slot output must match int.MaxValue output.");
            Assert(!hiOut.Contains("more; use map_city", StringComparison.Ordinal),
                $"HighCapacity spawn slot output must not truncate slots:\n{hiOut}");
            Assert(limit2Out.Contains("(+5 more; use map_city(cityId=3001))", StringComparison.Ordinal),
                $"Explicit limit 2 must report +5 more:\n{limit2Out}");
            for (int i = 0; i < 7; i++)
            {
                Assert(hiOut.Contains($"`Type{i}`:", StringComparison.Ordinal),
                    $"HighCapacity spawn slot output missing Type{i}:\n{hiOut}");
            }

            var outpost = new SettlementCompleteState { SettlementGuid = 3002UL, Status = "Camp", UnitSpawnSlots = city.UnitSpawnSlots };
            var outpostLines = (List<string>)miForPolicy.Invoke(null, new object[] { view, outpost, PromptBudgetPolicy.HighCapacity1M70 })!;
            Assert(outpostLines.Count == 0, "Non-city Camp must emit zero spawn slot lines even under HighCapacity.");
        });

        run("SR01-4: Era 0->1 curiosity/neolithic/outpost and culture reservation fields carry zero invented defaults", () =>
        {
            var era0View = BuildBaseView(empireIndex: 0, turn: 4, frame: 10, eraIndex: 0);
            era0View.EraAndCulture.EraStarsEarned = 0;
            era0View.EraAndCulture.EraStarsRequired = 1;
            var missingStar = new EraStarDto
            {
                DefinitionName = "EraStar_Neolithic_Knowledge",
                Orientation = "Scientist",
                UnlockedLevel = 0,
                MaxLevel = 1,
                CurrentScore = null,
                CurrentScoreExact = null,
                NextThreshold = null,
                NextThresholdExact = null,
                FameRewardKnown = false
            };
            string gap = EnginePanelInspector.FormatNextEraUnlockGapLine(era0View.EraAndCulture, false, new List<EraStarDto> { missingStar });
            Assert(gap.Contains("Need `1` more Era Star (`0/1`) for Era `1`", StringComparison.Ordinal) &&
                   !gap.Contains("closest:", StringComparison.Ordinal),
                $"Missing EraStar score/threshold must not invent a 0/0 candidate:\n{gap}");

            Assert(EnginePanelInspector.GetEra0NeolithicStarMetric(missingStar).Contains("Knowledge Curiosities", StringComparison.Ordinal),
                "Neolithic knowledge star metric must distinguish curiosities from technologies.");
            missingStar.LocalizedDescription = "Native localized curiosity counter 1/5";
            Assert(EnginePanelInspector.GetEra0NeolithicStarMetric(missingStar) == "Native localized curiosity counter 1/5",
                "LocalizedDescription must always take precedence over fallback label.");

            era0View.EraAndCulture.HasChosenNextFaction = true;
            era0View.EraAndCulture.NextFactionName = "Faction_Era1_Egyptians";
            era0View.EraAndCulture.IsNextFactionConfirmed = false;
            era0View.EraAndCulture.NextFactionChoice = new NextFactionChoiceDto
            {
                IsChosen = true,
                IsConfirmed = false,
                NextFactionName = "Faction_Era1_Egyptians",
                CanConfirm = null,
                CanCancel = null
            };
            var miPending = typeof(EnginePanelInspector).GetMethod("FormatPendingCultureConfirmationPanelLine", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(miPending != null, "Could not locate FormatPendingCultureConfirmationPanelLine.");
            string pendingLine = (string)miPending!.Invoke(null, new object[] { era0View })!;
            Assert(pendingLine.Contains("CanConfirm=`unknown`", StringComparison.Ordinal) &&
                   pendingLine.Contains("CanCancel=`unknown`", StringComparison.Ordinal),
                $"Pending culture banner must keep null validators as unknown:\n{pendingLine}");

            var unknownSlotCity = new SettlementCompleteState
            {
                SettlementGuid = 4001UL,
                Status = "City",
                UnitSpawnSlots = new List<UnitSpawnSlotDto>
                {
                    new() { UnitSpawnType = "", HasSpawnPoint = false, BuildAvailabilityKnown = false }
                }
            };
            var miForPolicy = typeof(EnginePanelInspector).GetMethod("FormatUnitSpawnSlotPanelLinesForPolicy", BindingFlags.NonPublic | BindingFlags.Static);
            string slotText = string.Join("\n", (List<string>)miForPolicy!.Invoke(null, new object[] { era0View, unknownSlotCity, PromptBudgetPolicy.HighCapacity1M70 })!);
            Assert(slotText.Contains("`unknown`:", StringComparison.Ordinal) &&
                   !slotText.Contains("BuildableUnit=", StringComparison.Ordinal),
                $"Missing spawn type/availability must emit unknown and omit BuildableUnit:\n{slotText}");
        });

        run("SR01-5: Modified panels and owned Era/Meta/Culture/EndGame/Affinity extractors pass line caps, LF, no-BOM, braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var caps = new (string Rel, int MaxLines, bool RequireLf)[]
            {
                ("src/HumankindArena.CliHost/Panels/AffinityChoicePanel.cs", 200, true),
                ("src/HumankindArena.CliHost/Panels/NationalProjects.cs", 400, true),
                ("src/HumankindArena.CliHost/Panels/Batch3SpawnAndCultureRendering.cs", 320, true),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs", 890, true),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.cs", 905, true),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.EndGameWarnings.cs", 200, true),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs", 905, false),
                ("src/HumankindArena.Orchestrator/Tests/SR01EarlyProgressTests.cs", 1000, true)
            };

            string nullZeroPat = @"\?\?\s*" + "0" + @"\b";
            string nullMaxPat = @"\?\?\s*int\." + "MaxValue" + @"\b";
            string emptyCatchPat = @"catch\s*\{\s*" + @"\}";
            string negOnePat = @"\b=\s*-" + "1" + @"\b";
            string secretPat = @"\bsk-" + "st-";
            var forbidden = new Regex(nullZeroPat + "|" + nullMaxPat + "|" + emptyCatchPat + "|" + negOnePat + "|" + secretPat, RegexOptions.CultureInvariant);

            foreach (var (rel, maxLines, requireLf) in caps)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                if (requireLf)
                    Assert(!bytes.Contains((byte)'\r'), $"{rel} must use pure LF line endings.");
                string text = File.ReadAllText(full);
                int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines (cap {maxLines}).");
                Assert(CountBracesLexically(text) == 0, $"{rel} has unbalanced braces.");
                Assert(!forbidden.IsMatch(text), $"{rel} triggered strict-gate forbidden pattern check.");
            }

            string nationalSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Panels/NationalProjects.cs"));
            Assert(!nationalSrc.Contains("const int maxShown = 6", StringComparison.Ordinal),
                "NationalProjects.cs must not keep hardcoded maxShown = 6 inside FormatNationalProjectCitySummary.");
            string spawnSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Panels/Batch3SpawnAndCultureRendering.cs"));
            Assert(!spawnSrc.Contains("allRows.Take(4)", StringComparison.Ordinal),
                "Batch3SpawnAndCultureRendering.cs must not keep hardcoded allRows.Take(4).");

            string extractorDir = Path.Combine(root, "src/HumankindLLMBridge/Extractors");
            var ownedExtractors = Directory.GetFiles(extractorDir, "*.cs")
                .Where(p =>
                {
                    string name = Path.GetFileName(p);
                    return name.Contains("Meta", StringComparison.OrdinalIgnoreCase) ||
                           name.Contains("Culture", StringComparison.OrdinalIgnoreCase) ||
                           name.Contains("Era", StringComparison.OrdinalIgnoreCase) ||
                           name.Contains("EndGame", StringComparison.OrdinalIgnoreCase) ||
                           name.Contains("Curiosit", StringComparison.OrdinalIgnoreCase) ||
                           name.Contains("Affinity", StringComparison.OrdinalIgnoreCase);
                })
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
            Assert(ownedExtractors.Length >= 10, $"Expected >=10 owned extractors, found {ownedExtractors.Length}.");
            foreach (string path in ownedExtractors)
            {
                string name = Path.GetFileName(path);
                string text = File.ReadAllText(path);
                Assert(!forbidden.IsMatch(text), $"Extractor {name} triggered strict-gate forbidden pattern check.");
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

    private static EmpireCompleteHumanView BuildBuilderAffinityView(int cityCount)
    {
        var view = BuildBaseView(empireIndex: 1, turn: 20, frame: 55, eraIndex: 1);
        view.EraAndCulture.AffinityOrientation = "Builder";
        var set = new AffinityChoiceSet
        {
            ViewerEmpireIndex = 1,
            Turn = 20,
            SandboxFrame = 55,
            Ability = AffinityChoices.Builder
        };
        for (int i = 0; i < cityCount; i++)
        {
            ulong id = (ulong)(101 + i);
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = id,
                Name = $"BuildCity{i}",
                Status = "City"
            });
            set.Targets.Add(new AffinityChoice
            {
                TargetId = id,
                FailureFlags = "None",
                ToggledOn = false,
                CooldownTurns = 0,
                ActiveDurationMaximum = 5,
                CooldownDuration = 4
            });
        }
        view.EraAndCulture.AffinityTargets = set;
        return view;
    }

    private static EmpireCompleteHumanView BuildExpansionistSitesView(int siteCount)
    {
        var view = BuildBaseView(empireIndex: 1, turn: 25, frame: 70, eraIndex: 1);
        view.EraAndCulture.AffinityOrientation = "Expansionist";
        view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 2 });
        view.Map.HexTilesIncluded = true;
        for (int i = 0; i < siteCount; i++)
        {
            int col = 2 + i;
            int row = 3;
            int tile = row * view.Meta.WorldWidth + col;
            int terr = 10 + i;
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = terr,
                OwnerEmpireIndex = 2,
                AdminCenterTileIndex = tile,
                SettlementStatus = "Camp",
                SettlementCenterTileIndex = tile
            });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = tile,
                Column = col,
                Row = row,
                TerritoryIndex = terr,
                VisibilityState = "LiveVisible",
                DistrictName = "Extension_AdminCenter"
            });
        }
        view.EraAndCulture.AffinityTargets = new AffinityChoiceSet
        {
            ViewerEmpireIndex = 1,
            Turn = 25,
            SandboxFrame = 70,
            Ability = AffinityChoices.Expansionist
        };
        return view;
    }

    private static EmpireCompleteHumanView BuildNationalProjectView(int buildableCount, int blockedCount)
    {
        var view = BuildBaseView(empireIndex: 1, turn: 80, frame: 240, eraIndex: 2);
        const string defName = "Extension_NationalProject_SpaceRace_Level1";
        int total = buildableCount + blockedCount;
        for (int c = 0; c < total; c++)
        {
            bool canBuild = c < buildableCount;
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = (ulong)(2000 + c),
                Name = canBuild ? $"ProjCity{c}" : $"BlockedCity{c}",
                Status = "City",
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = defName,
                        Category = "NationalProject",
                        IsPositionable = true,
                        IsAvailable = canBuild,
                        FailureFlags = canBuild ? "None" : "NoValidTileInRegion",
                        ProductionCostExact = 6350m
                    }
                }
            });
        }
        view.WondersAndProjects.NationalProjectDefinitions = new List<NationalProjectDefinitionDto>
        {
            new()
            {
                ViewerEmpireIndex = 1,
                Family = "NationalProjectFamily_SpaceRace",
                DefinitionName = defName,
                NationalProjectLevel = 1,
                NeedToBeUnlocked = true,
                IsUnlocked = true,
                IsForbidden = false,
                ProductionCostExact = 6350m
            }
        };
        return view;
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
                    else
                    {
                        interpStack.Push((verbatim, depth));
                        depth++;
                        i++;
                        return;
                    }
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
            if (c == '/' && i + 1 < n && s[i + 1] == '/')
            {
                while (i < n && s[i] != '\n') i++;
            }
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
                    if (s[i] == '"')
                    {
                        if (i + 1 < n && s[i + 1] == '"') i += 2;
                        else { i++; break; }
                    }
                    else i++;
                }
            }
            else if (c == '"' || c == '\'')
            {
                char q = c;
                i++;
                while (i < n)
                {
                    if (s[i] == '\\') i += 2;
                    else if (s[i] == q) { i++; break; }
                    else i++;
                }
            }
            else if (c == '{')
            {
                depth++;
                i++;
            }
            else if (c == '}')
            {
                depth--;
                i++;
                if (interpStack.Count > 0 && depth == interpStack.Peek().EnterDepth)
                {
                    var top = interpStack.Pop();
                    ScanInterpolatedText(top.Verbatim);
                }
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
            throw new InvalidOperationException("SR01EarlyProgress assertion failed: " + message);
    }
}
