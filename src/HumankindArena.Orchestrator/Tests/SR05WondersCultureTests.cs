using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-05 Wonders &amp; Culture verification suite (ships in SR-06):
/// - SR05-WC-1: NationalProjectFacts unlocks full active-ruleset NationalProjectDefinitionDto extraction,
///   guards off-sync RPN dispatch, and replaces silent 0 fallbacks in L1 NationalProjectInfo reads with int.MinValue.
/// - SR05-WC-2: NationalProjectReadings.Scoped accepts public active-ruleset stage definitions while preserving
///   all viewer-seat, uniqueness, chain, retired-field, and family-collision security invariants.
/// - SR05-WC-3: NationalProjects keeps Era 0-3 compact HUD [L2.5] clean while exposing full catalog in wonders panel
///   and InspectNationalProjectFamily, and retains unknownForbidden visibility on active/mixed views.
/// - SR05-WC-4: SocietyWondersEventsExtractor preserves full CulturalOsmosisDto field mapping and CulturalBeliefInfo
///   Data.Length bounds safety.
/// - SR05-WC-5: Line caps, exact EOL preservation, zero BOM, lexical delimiter balance, and strict-gate purity.
/// </summary>
public static class SR05WondersCultureTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR05-WC-1: NationalProjectFacts unlocks full active-ruleset definitions with sync-safe RPN and unknown sentinels", () =>
        {
            string root = FindRepoRoot();
            string code = StripComments(File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/NationalProjectFacts.cs")));

            Assert(!code.Contains("if (families.Count==0 && observed.Count==0)return;", StringComparison.Ordinal) &&
                   !code.Contains("if (!families.Contains(family))continue;", StringComparison.Ordinal),
                "ReadNationalProjectDefinitions must emit all active, non-obsolete, DLC-enabled NationalProjectDefinition stages.");
            Assert(code.Contains("d.IsObsolete || d.IsScenarioObsolete", StringComparison.Ordinal) &&
                   code.Contains("d.Name==d.Family", StringComparison.Ordinal) &&
                   code.Contains("!ActiveContent(d.DLCPrerequisite)", StringComparison.Ordinal),
                "Active-ruleset filtering must keep obsolete, empty, self-family, and DLC checks.");
            Assert(code.Contains("internal static int? EvaluateNationalProjectExclusionRadiusL1(NationalProjectDefinition stage, int viewer)", StringComparison.Ordinal) &&
                   code.Contains("EvaluateNationalProjectExclusionRadiusCore(d, me, onSandboxSync)", StringComparison.Ordinal) &&
                   code.Contains("if (!allowSyncRpnDispatch && !MetaEraL1Facts.IsOnSandboxSyncThreadSafe())", StringComparison.Ordinal) &&
                   code.Contains("if (StaticString.IsNullOrEmpty(stage.ExclusionRadiusRpnReference.ElementName))", StringComparison.Ordinal),
                "Off-sync captures must not thrash TryExecuteOnSandboxSyncThread across every ruleset stage.");
            Assert(code.Contains("int iterCount = int.MinValue;", StringComparison.Ordinal) &&
                   code.Contains("ProjectScience.NpExclusionRadius?.GetValue(np) is int er ? er : int.MinValue;", StringComparison.Ordinal),
                "TryReadL1NationalProjectInfos must preserve unknown IterationCount/ExclusionRadius instead of fabricating 0.");
            Assert(code.Contains("SandboxCostCache.TryGetEwcProductionCost(me, pair.Key, out var cachedCost)", StringComparison.Ordinal) &&
                   code.Contains("ExclusionRadius=exclusionRadius", StringComparison.Ordinal) &&
                   code.Contains("ProductionCostExact=productionCostExact", StringComparison.Ordinal),
                "NationalProjectDefinitionDto must keep ExclusionRadius, ProductionCostExact, and SandboxCostCache fallback.");
        });

        run("SR05-WC-2: NationalProjectReadings.Scoped accepts public ruleset definitions and rejects all spoofing vectors", () =>
        {
            var view = BuildLockedRulesetView();
            Assert(NationalProjectReadings.Scoped(view),
                "Public active-ruleset locked definitions must pass NationalProjectReadings.Scoped.");
            Assert(PlayerViewBoundary.HasSafeProjects(view, new HashSet<int>()),
                "Public active-ruleset locked definitions must pass PlayerViewBoundary.HasSafeProjects.");

            var badSeat = BuildLockedRulesetView();
            badSeat.WondersAndProjects.NationalProjectDefinitions[0].ViewerEmpireIndex = 2;
            Assert(!NationalProjectReadings.Scoped(badSeat), "Foreign ViewerEmpireIndex must be rejected.");

            var dupDef = BuildLockedRulesetView();
            dupDef.WondersAndProjects.NationalProjectDefinitions.Add(new NationalProjectDefinitionDto
            {
                ViewerEmpireIndex = 1,
                Family = "NationalProjectFamily_SpaceRace",
                DefinitionName = dupDef.WondersAndProjects.NationalProjectDefinitions[0].DefinitionName,
                HasNextProject = false
            });
            Assert(!NationalProjectReadings.Scoped(dupDef), "Duplicate DefinitionName must be rejected.");

            var crossCollision = BuildLockedRulesetView();
            crossCollision.WondersAndProjects.NationalProjectDefinitions.Add(new NationalProjectDefinitionDto
            {
                ViewerEmpireIndex = 1,
                Family = "NationalProjectFamily_Other",
                DefinitionName = "NationalProjectFamily_SpaceRace",
                HasNextProject = false
            });
            Assert(!NationalProjectReadings.Scoped(crossCollision), "DefinitionName matching another family name must be rejected.");

            var badChain = BuildLockedRulesetView();
            badChain.WondersAndProjects.NationalProjectDefinitions[0].NextProjectDefinitionName = "Extension_NationalProject_Satellite_Level1";
            Assert(!NationalProjectReadings.Scoped(badChain), "Cross-family NextProjectDefinitionName must be rejected.");

            var badFalseChain = BuildLockedRulesetView();
            badFalseChain.WondersAndProjects.NationalProjectDefinitions[1].HasNextProject = false;
            badFalseChain.WondersAndProjects.NationalProjectDefinitions[1].NextProjectDefinitionName = "Ghost";
            Assert(!NationalProjectReadings.Scoped(badFalseChain), "HasNextProject=false with non-empty successor must be rejected.");

            var foreignHistory = BuildLockedRulesetView();
            foreignHistory.WondersAndProjects.NationalProjects.Add(new NationalProjectDto
            {
                Guid = 7001UL,
                Family = "NationalProjectFamily_SpaceRace",
                EmpireIndex = 2,
                IsOwnEmpire = false
            });
            Assert(!NationalProjectReadings.Scoped(foreignHistory), "Foreign NationalProject history must be rejected.");
        });

        run("SR05-WC-3: Compact HUD [L2.5] hides locked Era 0-3 families while full wonders panel exposes full catalog", () =>
        {
            var miForPolicy = typeof(EnginePanelInspector).GetMethod("NationalProjectsOverviewForPolicy", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(miForPolicy != null, "Expected internal EnginePanelInspector.NationalProjectsOverviewForPolicy.");

            var lockedView = BuildLockedRulesetView();
            string compactLegacy = (string)(miForPolicy!.Invoke(null, new object?[] { lockedView, true, PromptBudgetPolicy.Legacy80K }) ?? string.Empty);
            string compactHigh = (string)(miForPolicy.Invoke(null, new object?[] { lockedView, true, PromptBudgetPolicy.HighCapacity1M70 }) ?? string.Empty);
            Assert(compactLegacy.Length == 0 && compactHigh.Length == 0,
                $"Locked Era 0-3 ruleset families must not flood compact [L2.5]:\nLEG={compactLegacy}\nHI={compactHigh}");

            string fullWonders = EnginePanelInspector.InspectPanel(lockedView, "wonders", null);
            Assert(fullWonders.Contains("NationalProjectFamily_SpaceRace", StringComparison.Ordinal) &&
                   fullWonders.Contains("NationalProjectFamily_Satellite", StringComparison.Ordinal) &&
                   fullWonders.Contains("NationalProjectFamily_Nuclear", StringComparison.Ordinal) &&
                   fullWonders.Contains("History unknown (no family history observed)", StringComparison.Ordinal) &&
                   fullWonders.Contains("`0/2` stage(s) unlocked & not forbidden", StringComparison.Ordinal),
                $"Full wonders panel must expose all active ruleset families:\n{fullWonders}");

            string detail = EnginePanelInspector.InspectNationalProjectFamily(lockedView, new DefinitionInspectionRequestDto
            {
                DefinitionType = "constructible",
                DefinitionName = "NationalProjectFamily_SpaceRace"
            }) ?? string.Empty;
            Assert(detail.Contains("No family history was observed (completed count unknown).", StringComparison.Ordinal) &&
                   detail.Contains("Extension_NationalProject_SpaceRace_Level1", StringComparison.Ordinal) &&
                   detail.Contains("Extension_NationalProject_SpaceRace_Level2", StringComparison.Ordinal),
                $"InspectNationalProjectFamily must expose public ruleset stages cleanly:\n{detail}");

            var mixedView = BuildLockedRulesetView();
            mixedView.WondersAndProjects.NationalProjectDefinitions.Add(new NationalProjectDefinitionDto
            {
                ViewerEmpireIndex = 1,
                Family = "NationalProjectFamily_Active",
                DefinitionName = "Extension_NationalProject_Active_Level1",
                NationalProjectLevel = 1,
                NeedToBeUnlocked = true,
                IsUnlocked = true,
                IsForbidden = null,
                HasNextProject = false,
                ProductionCostExact = 4200m
            });
            string mixedCompact = (string)(miForPolicy.Invoke(null, new object?[] { mixedView, true, PromptBudgetPolicy.HighCapacity1M70 }) ?? string.Empty);
            Assert(mixedCompact.Contains("NationalProjectFamily_Active", StringComparison.Ordinal) &&
                   mixedCompact.Contains("unlocked; prohibition status unknown (availability unconfirmed).", StringComparison.Ordinal) &&
                   mixedCompact.Contains("(3 locked/inactive project family(ies) omitted; inspect full catalog in view_panel(tab=\"wonders\").)", StringComparison.Ordinal) &&
                   !mixedCompact.Contains("NationalProjectFamily_SpaceRace", StringComparison.Ordinal) &&
                   !mixedCompact.Contains("more", StringComparison.Ordinal),
                $"Mixed compact view must show active/unknownForbidden family and omit locked families cleanly:\n{mixedCompact}");
        });

        run("SR05-WC-4: CulturalOsmosisDto preserves all 22 live public fields and CulturalBeliefInfo checks Data.Length", () =>
        {
            string root = FindRepoRoot();
            string code = StripComments(File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs")));
            Assert(code.Contains("Math.Min(Math.Min(cultureSnap.CulturalBeliefInfo.Length, cultureSnap.CulturalBeliefInfo.Data.Length), worldSnap.Territories.Length)", StringComparison.Ordinal),
                "CulturalBeliefInfo loop must guard against Length > Data.Length.");
            string[] expectedAssignments =
            {
                "IsChoice=choice",
                "PlayerEventId=token",
                "PurchaseOrderValid=purchase",
                "DiscardOrderValid=discard",
                "SettlementGuid = city.SettlementGuid",
                "TerritoryIndex = city.MainTerritoryIndex",
                "Receiver = me.EmpireIndex",
                "AcceptMoneyCost = NativeValue.Price(osm.AcceptMoneyCost)",
                "AcceptMoneyCostExact = NativeValue.ExactPrice(osm.AcceptMoneyCost)",
                "DiscardInfluenceCost = NativeValue.Price(osm.DiscardInfluenceCost)",
                "DiscardInfluenceCostExact = NativeValue.ExactPrice(osm.DiscardInfluenceCost)",
                "DiscardScienceBoost = NativeValue.Number(osm.DiscardScienceBoost)",
                "DiscardScienceBoostExact = NativeValue.Exact(osm.DiscardScienceBoost)",
                "AcceptFailureFlags = osm.AcceptFailureFlags.ToString()",
                "DiscardFailureFlags = osm.DiscardFailureFlags.ToString()",
                "DiscardTriggeringGrievanceType = osm.DiscardTriggeringGrievanceType.ToString()",
                "CivicsPublicOrderPenalty = osm.EventType==CulturalOsmosisEventInfo.Type.CivicsShakedown",
                "CivicsPublicOrderPenaltyExact = osm.EventType==CulturalOsmosisEventInfo.Type.CivicsShakedown",
                "InfluencerEmpireIndex = DiplomaticViewerRules.KnownMajorOrUnknown(view.Meta,osm.ProposingEmpireIndex)",
                "OsmosisType = osm.EventType.ToString()",
                "ItemName = osm.ItemName.ToString()",
                "CivicChoiceName = osm.CivicChoiceName.ToString()",
                "EffectsDefinition = osm.OsmosisEffectsDefinitionName.ToString()",
                "SpyingOsmosis = osm.SpyingOsmosis",
                "Details = FormatOsmosisDetails(osm)"
            };
            foreach (string token in expectedAssignments)
            {
                Assert(code.Contains(token, StringComparison.Ordinal),
                    "SocietyWondersEventsExtractor.cs missing CulturalOsmosisDto field mapping: " + token);
            }
            Assert(!code.Contains("SettlementGuid = 0", StringComparison.Ordinal) &&
                   !code.Contains("PoolAllocationIndex =", StringComparison.Ordinal),
                "CulturalOsmosisDto must not emit fabricated zero SettlementGuid or private PoolAllocationIndex.");
        });

        run("SR05-WC-5: All SR-05 Wonders/Culture files pass line caps, exact EOL, zero BOM, lexical balance, and strict purity", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, bool ExpectLf, bool StrictCodeScan)[] files =
            {
                ("src/HumankindLLMBridge/Extractors/NationalProjectFacts.cs", 960, true, true),
                ("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs", 960, false, false),
                ("src/HumankindArena.CliHost/Panels/NationalProjects.cs", 400, true, true),
                ("src/PlayerScope/PlayerRules/NationalProjectReadings.cs", 150, true, true),
                ("src/HumankindArena.Orchestrator/Tests/NationalProject17Tests.cs", 300, true, false),
                ("src/HumankindArena.Orchestrator/Tests/SR05WondersCultureTests.cs", 1000, true, true)
            };
            string nullZeroPat = @"\?\?\s*" + "0" + @"(?:\b|m|f|d|L|UL)";
            string negOnePat = @"(?<![><=!])=\s*-" + "1" + @"\b";
            string gvodPat = @"\.GetValueOr" + @"Default\(";
            string emptyCatchPat = @"catch\s*(\([^)]*\))?\s*\{\s*\}";
            string purgePat = @"\bmust" + @"Purge\b";
            string secretPat = @"\bsk-" + "st-";
            var strictForbidden = new Regex(
                nullZeroPat + "|" + negOnePat + "|" + gvodPat + "|" + emptyCatchPat + "|" + purgePat + "|" + secretPat,
                RegexOptions.CultureInvariant);

            foreach (var (rel, cap, expectLf, strictScan) in files)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                    rel + " must not contain a UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= cap, $"{rel} exceeded cap ({lines} > {cap}).");
                if (expectLf)
                    Assert(!text.Contains('\r'), rel + " must use pure LF.");
                else
                    Assert(Regex.Matches(text, "\r\n").Count == text.Count(c => c == '\n'), rel + " must preserve pure CRLF.");

                var (br, pa, bk) = CheckDelimiterBalance(text);
                Assert(br == 0 && pa == 0 && bk == 0, $"{rel} has unbalanced delimiters ({br}/{pa}/{bk}).");
                Assert(!Regex.IsMatch(text, secretPat, RegexOptions.CultureInvariant), rel + " contains forbidden secret prefix.");
                if (strictScan)
                {
                    string stripped = StripCommentsAndStrings(text);
                    Assert(!strictForbidden.IsMatch(stripped), rel + " triggered strict-gate forbidden pattern check.");
                }
            }
        });
    }

    private static EmpireCompleteHumanView BuildLockedRulesetView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "sr05-wc",
            LoadId = "sr05-wc-load",
            BridgeVersion = "0.6.20",
            EmpireIndex = 1,
            Turn = 45,
            SandboxFrame = 180,
            WorldWidth = 40,
            WorldHeight = 24,
            WorldWrap = true
        },
        Map = new MapVisionState { HexTilesIncluded = true },
        WondersAndProjects = new WondersAndProjectsState
        {
            NationalProjects = new List<NationalProjectDto>(),
            NationalProjectDefinitions = new List<NationalProjectDefinitionDto>
            {
                new()
                {
                    ViewerEmpireIndex = 1,
                    Family = "NationalProjectFamily_SpaceRace",
                    DefinitionName = "Extension_NationalProject_SpaceRace_Level1",
                    NationalProjectLevel = 1,
                    NeedToBeUnlocked = true,
                    IsUnlocked = false,
                    IsForbidden = false,
                    HasNextProject = true,
                    NextProjectDefinitionName = "Extension_NationalProject_SpaceRace_Level2",
                    ExclusionRadius = 1,
                    ProductionCostExact = 6350m
                },
                new()
                {
                    ViewerEmpireIndex = 1,
                    Family = "NationalProjectFamily_SpaceRace",
                    DefinitionName = "Extension_NationalProject_SpaceRace_Level2",
                    NationalProjectLevel = 2,
                    NeedToBeUnlocked = true,
                    IsUnlocked = false,
                    IsForbidden = false,
                    HasNextProject = false,
                    ExclusionRadius = 1,
                    ProductionCostExact = 8400m
                },
                new()
                {
                    ViewerEmpireIndex = 1,
                    Family = "NationalProjectFamily_Satellite",
                    DefinitionName = "Extension_NationalProject_Satellite_Level1",
                    NationalProjectLevel = 1,
                    NeedToBeUnlocked = true,
                    IsUnlocked = false,
                    IsForbidden = false,
                    HasNextProject = false,
                    ExclusionRadius = 1,
                    ProductionCostExact = 5000m
                },
                new()
                {
                    ViewerEmpireIndex = 1,
                    Family = "NationalProjectFamily_Nuclear",
                    DefinitionName = "Extension_NationalProject_Nuclear_Level1",
                    NationalProjectLevel = 1,
                    NeedToBeUnlocked = true,
                    IsUnlocked = false,
                    IsForbidden = false,
                    HasNextProject = false,
                    ExclusionRadius = 2,
                    ProductionCostExact = 3500m
                }
            }
        }
    };

    private static string StripComments(string source) =>
        Regex.Replace(source, @"//[^\r\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

    private static (int Braces, int Parens, int Brackets) CheckDelimiterBalance(string s)
    {
        int i = 0, n = s.Length, br = 0, pa = 0, bk = 0;
        var interp = new Stack<(bool Verbatim, int EnterDepth)>();
        void ScanInterp(bool verbatim)
        {
            while (i < n)
            {
                char ch = s[i];
                if (ch == '{')
                {
                    if (i + 1 < n && s[i + 1] == '{') i += 2;
                    else { interp.Push((verbatim, br)); br++; i++; return; }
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
                ScanInterp(verbatim);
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
                char q = c; i++;
                while (i < n) { if (s[i] == '\\') i += 2; else if (s[i] == q) { i++; break; } else i++; }
            }
            else if (c == '{') { br++; i++; }
            else if (c == '}')
            {
                br--; i++;
                if (interp.Count > 0 && br == interp.Peek().EnterDepth)
                    ScanInterp(interp.Pop().Verbatim);
            }
            else if (c == '(') { pa++; i++; }
            else if (c == ')') { pa--; i++; }
            else if (c == '[') { bk++; i++; }
            else if (c == ']') { bk--; i++; }
            else i++;
        }
        return (interp.Count == 0 ? br : br + interp.Count, pa, bk);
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
            throw new InvalidOperationException("SR05WondersCulture assertion failed: " + message);
    }
}
