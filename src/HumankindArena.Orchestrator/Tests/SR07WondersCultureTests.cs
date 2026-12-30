using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;
using QueueTool = HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-07 Wonders, SharedProject (R20), and CulturalOsmosis verification suite:
/// - SR07-WC-1 (R20): Same city / same active EmpireWideConstruction across before-siege, during-siege
///   (SettlementBesieged|ConstructionInsideBattle), and after-siege-lift transitions in both MakeQueuePlan
///   and view_panel(tab="wonders") eligibility output, plus post-join leave_shared binding parity.
/// - SR07-WC-2 (T296): Live CulturalOsmosisDto rows (TechnologyForSale, CivicsShakedown with Undefined
///   AcceptFailureFlags, passive ScientificOsmosis) surface cityId, eventId, Effects, exact costs/boost/penalty,
///   grievance, button states, and resolve_event routing in view_panel(tab="cultures") while never offering
///   resolve_event on passive ScientificOsmosis.
/// - SR07-WC-3 (T420): LateSocietyEconomyPanels.FormatNationalProjectBonuses renders all 7 NationalProjectBonusDto
///   fields and view_panel(tab="wonders") keeps foreign active EWC rows FoW-masked.
/// - SR07-WC-4: Exact line caps (WondersAndDeedsPanels.cs == 853L CRLF, ProgressionAndSocietyPanels.cs == 905L CRLF),
///   new partial helpers pure LF, zero BOM, lexical delimiter balance, and strict-gate purity.
/// </summary>
public static class SR07WondersCultureTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR07-WC-1 (R20): SharedProject before/during/after siege transitions stay consistent across panel and queue tool", () =>
        {
            const string parentDef = "Extension_HolySite_Zoroastrism";
            const string partDef = "EmpireWideConstructionParticipation_Extension_HolySite_Zoroastrism";
            const ulong cityGuid = 1820UL;

            EmpireCompleteHumanView MakeView(int frame, bool isAvailable, string fullFlags, bool joined)
            {
                var city = new SettlementCompleteState
                {
                    SettlementGuid = cityGuid,
                    Name = "BesiegedCity",
                    Status = "City",
                    ConstructionQueue = new List<QueuedConstructionDto>
                    {
                        new() { QueueIndex = 0, ConstructionId = 10UL, DefinitionName = "Workshop", TargetTileIndex = -1 }
                    },
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new()
                        {
                            DefinitionName = partDef,
                            Category = "EmpireWideConstructionParticipation",
                            IsSharedParticipation = true,
                            IsAvailable = isAvailable,
                            FailureFlags = isAvailable ? "None" : "SettlementBesieged",
                            FullFailureFlags = fullFlags
                        }
                    }
                };
                if (joined)
                {
                    city.ConstructionQueue.Add(new QueuedConstructionDto
                    {
                        QueueIndex = 1, ConstructionId = 11UL, DefinitionName = partDef, TargetTileIndex = -1
                    });
                }
                var v = new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        GameId = "sr07-r20", LoadId = "sr07-r20-load", BridgeVersion = "0.6.20",
                        EmpireIndex = 0, Turn = 94, SandboxFrame = frame,
                        WorldWidth = 40, WorldHeight = 24, WorldWrap = true, NumberOfMajorEmpires = 4
                    },
                    Map = new MapVisionState { HexTilesIncluded = true },
                    Settlements = new List<SettlementCompleteState> { city },
                    WondersAndProjects = new WondersAndProjectsState
                    {
                        EmpireWideConstructions = new List<EmpireWideConstructionDto>
                        {
                            new()
                            {
                                DefinitionName = parentDef,
                                ParticipationDefinitionName = partDef,
                                IsAllocated = true,
                                EmpireIndex = 0,
                                Status = "InConstruction",
                                TileIndex = 90,
                                Cost = 800f,
                                CostExact = 800m,
                                Invested = 200f,
                                InvestedExact = 200m,
                                ParticipantsObserved = true,
                                ProjectReference = SharedProjectExit.Bind("sr07-r20-load", 0, 2, 90, parentDef, partDef),
                                ParticipatingSettlementGuids = joined ? new List<ulong> { cityGuid } : new List<ulong>()
                            }
                        }
                    }
                };
                return v;
            }

            var shareArgs = new Dictionary<string, string>
            {
                ["op"] = "shared", ["cityId"] = "1820", ["item"] = partDef
            };

            // Before siege: eligible in panel and queueable.
            var beforeSiege = MakeView(frame: 280, isAvailable: true, fullFlags: "None", joined: false);
            string panelBefore = EnginePanelInspector.InspectPanel(beforeSiege, "wonders", null);
            Assert(panelBefore.Contains("Eligible: BesiegedCity", StringComparison.Ordinal) &&
                   !panelBefore.Contains("Blocked:", StringComparison.Ordinal),
                $"Before siege panel must show Eligible: BesiegedCity:\n{panelBefore}");
            var planBefore = QueueTool.MakeQueuePlan(beforeSiege, "r20-before", shareArgs, false);
            Assert(planBefore.Orders.Single().ActionType == "participate_shared_project",
                "Before siege shared join must succeed.");

            // During siege: blocked with exact flags in both panel and queue rejection.
            var duringSiege = MakeView(frame: 291, isAvailable: false,
                fullFlags: "SettlementBesieged|ConstructionInsideBattle", joined: false);
            string panelDuring = EnginePanelInspector.InspectPanel(duringSiege, "wonders", null);
            Assert(panelDuring.Contains("Blocked: 1 city [SettlementBesieged|ConstructionInsideBattle] (BesiegedCity)", StringComparison.Ordinal) &&
                   !panelDuring.Contains("Eligible: BesiegedCity", StringComparison.Ordinal),
                $"During siege panel must show exact blocker and city:\n{panelDuring}");
            string rejectedCode = string.Empty;
            string rejectedMsg = string.Empty;
            try
            {
                QueueTool.MakeQueuePlan(duringSiege, "r20-during", shareArgs, false);
            }
            catch (QueueTool.QueueInputException ex)
            {
                rejectedCode = ex.Code;
                rejectedMsg = ex.Message;
            }
            Assert(rejectedCode == "SharedProjectUnavailable" &&
                   rejectedMsg.Contains("SettlementBesieged|ConstructionInsideBattle", StringComparison.Ordinal),
                $"During siege must reject with exact flags, got {rejectedCode}: {rejectedMsg}");

            // After siege lifts: eligible again, join verifies, and leave_shared binds cleanly.
            var afterSiege = MakeView(frame: 305, isAvailable: true, fullFlags: "None", joined: false);
            string panelAfter = EnginePanelInspector.InspectPanel(afterSiege, "wonders", null);
            Assert(panelAfter.Contains("Eligible: BesiegedCity", StringComparison.Ordinal) &&
                   !panelAfter.Contains("SettlementBesieged", StringComparison.Ordinal),
                $"After siege panel must restore Eligible: BesiegedCity:\n{panelAfter}");
            var planAfter = QueueTool.MakeQueuePlan(afterSiege, "r20-after", shareArgs, false);
            var joinedView = MakeView(frame: 306, isAvailable: true, fullFlags: "None", joined: true);
            Assert(QueueTool.MatchesQueueEdit(afterSiege, joinedView, planAfter.Orders, false),
                "After siege join must satisfy MatchesQueueEdit.");

            string panelJoined = EnginePanelInspector.InspectPanel(joinedView, "wonders", null);
            Assert(panelJoined.Contains("op=\"leave_shared\", item=\"" + partDef + "\"", StringComparison.Ordinal) &&
                   !panelJoined.Contains("Eligible: BesiegedCity", StringComparison.Ordinal),
                $"Joined city must show leave_shared hint and not repeat under Eligible:\n{panelJoined}");
            var leavePlan = QueueTool.MakeQueuePlan(joinedView, "r20-leave", new Dictionary<string, string>
            {
                ["op"] = "leave_shared", ["cityId"] = "1820", ["item"] = partDef
            }, false);
            var leftView = MakeView(frame: 307, isAvailable: true, fullFlags: "None", joined: false);
            Assert(QueueTool.MatchesQueueEdit(joinedView, leftView, leavePlan.Orders, false),
                "After siege leave_shared must satisfy MatchesQueueEdit.");
        });

        run("SR07-WC-2 (T296): Cultures panel surfaces full live CulturalOsmosisDto terms, eventId, cityId, and routing", () =>
        {
            const ulong cityGuid = 3301UL;
            string techTok = PlayerEventIdentity.Offer(1, 296, 0, 2, cityGuid, "TechnologyForSale", "Tech_Era4_Steam", "", "sr07-osm");
            string civicTok = PlayerEventIdentity.Offer(1, 296, 1, 2, cityGuid, "CivicsShakedown", "Civics_Army04", "Civics_Army04_Choice01", "sr07-osm");
            string passiveTok = PlayerEventIdentity.Offer(1, 296, 2, 2, cityGuid, "ScientificOsmosis", "Tech_Era4_Printing", "", "sr07-osm");

            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "sr07-osm", LoadId = "sr07-osm-load", BridgeVersion = "0.6.20",
                    EmpireIndex = 1, Turn = 296, SandboxFrame = 1200,
                    WorldWidth = 40, WorldHeight = 24, WorldWrap = true, NumberOfMajorEmpires = 4,
                    KnownFameStandings = new List<FameStandingDto>
                    {
                        new() { EmpireIndex = 1 },
                        new() { EmpireIndex = 2 }
                    }
                },
                Map = new MapVisionState { HexTilesIncluded = true },
                EraAndCulture = new EraAndCultureState { CurrentEraIndex = 4, CurrentFactionName = "Faction_Era4_England" },
                Settlements = new List<SettlementCompleteState>
                {
                    new() { SettlementGuid = cityGuid, Name = "CapOsm", Status = "City", MainTerritoryIndex = 12 }
                },
                CultureAndCivics = new CultureAndCivicsState
                {
                    OsmosisListComplete = true,
                    ActiveOsmosisEvents = new List<CulturalOsmosisDto>
                    {
                        new()
                        {
                            IsChoice = true, PlayerEventId = techTok, Receiver = 1, InfluencerEmpireIndex = 2,
                            SettlementGuid = cityGuid, TerritoryIndex = 12,
                            OsmosisType = "TechnologyForSale", ItemName = "Tech_Era4_Steam",
                            EffectsDefinition = "OsmosisEffects_TechForSale", SpyingOsmosis = false,
                            PurchaseOrderValid = true, DiscardOrderValid = true,
                            AcceptMoneyCostExact = 450m, DiscardInfluenceCostExact = 0m, DiscardScienceBoostExact = 120m,
                            AcceptFailureFlags = "None", DiscardFailureFlags = "None"
                        },
                        new()
                        {
                            IsChoice = true, PlayerEventId = civicTok, Receiver = 1, InfluencerEmpireIndex = 2,
                            SettlementGuid = cityGuid, TerritoryIndex = 12,
                            OsmosisType = "CivicsShakedown", ItemName = "Civics_Army04",
                            CivicChoiceName = "Civics_Army04_Choice01",
                            EffectsDefinition = "OsmosisEffects_CivicsShakedown", SpyingOsmosis = true,
                            PurchaseOrderValid = true, DiscardOrderValid = true,
                            AcceptMoneyCostExact = 0m, DiscardInfluenceCostExact = 180m,
                            CivicsPublicOrderPenaltyExact = -15m,
                            DiscardTriggeringGrievanceType = "OsmosisCivicRefused",
                            AcceptFailureFlags = "Undefined", DiscardFailureFlags = "None"
                        },
                        new()
                        {
                            IsChoice = false, PlayerEventId = passiveTok, Receiver = 1, InfluencerEmpireIndex = 2,
                            SettlementGuid = cityGuid, TerritoryIndex = 12,
                            OsmosisType = "ScientificOsmosis", ItemName = "Tech_Era4_Printing",
                            EffectsDefinition = "OsmosisEffects_Scientific", SpyingOsmosis = false,
                            AcceptFailureFlags = "Undefined", DiscardFailureFlags = "Undefined"
                        }
                    }
                }
            };

            Assert(PlayerEventIdentity.Scoped(view), "Fixture must satisfy PlayerEventIdentity.Scoped.");
            string panel = EnginePanelInspector.InspectPanel(view, "cultures", null);
            Assert(panel.Contains("[Organic Osmosis]", StringComparison.Ordinal) &&
                   panel.Contains("[SPY OSMOSIS]", StringComparison.Ordinal) &&
                   panel.Contains("OrderPurchaseCulturalOsmosisEvent", StringComparison.Ordinal) &&
                   panel.Contains("cityId=3301", StringComparison.Ordinal) &&
                   panel.Contains("Effects=`OsmosisEffects_TechForSale`", StringComparison.Ordinal) &&
                   panel.Contains("cost 450 Money", StringComparison.Ordinal) &&
                   panel.Contains("+120 Science", StringComparison.Ordinal) &&
                   panel.Contains("available (native flag Undefined)", StringComparison.Ordinal) &&
                   panel.Contains("cost 180 Influence", StringComparison.Ordinal) &&
                   panel.Contains("public order penalty value -15", StringComparison.Ordinal) &&
                   panel.Contains("grievance=OsmosisCivicRefused", StringComparison.Ordinal) &&
                   panel.Contains($"resolve_event(eventId=\"{techTok}\", choice=\"purchase\" | \"discard\")", StringComparison.Ordinal) &&
                   panel.Contains($"resolve_event(eventId=\"{civicTok}\", choice=\"purchase\" | \"discard\")", StringComparison.Ordinal) &&
                   !panel.Contains($"resolve_event(eventId=\"{passiveTok}\"", StringComparison.Ordinal),
                $"Cultures panel must render full live osmosis terms and gate resolve_event strictly to actionable choices:\n{panel}");
        });

        run("SR07-WC-3 (T420): NationalProjectBonusDto renders all 7 fields and foreign EWCs remain FoW-masked", () =>
        {
            var bonus = new NationalProjectBonusDto
            {
                ProjectGuid = 9901UL,
                DefinitionName = "Extension_NationalProject_SpaceRace_Level1",
                NationalProjectFamily = "NationalProjectFamily_SpaceRace",
                SuccessfulIterations = 2,
                SuccessfulIterationsExact = 2m,
                BonusMoneyNetExact = 15m,
                BonusScienceNetExact = 25m
            };
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "sr07-t420", LoadId = "sr07-t420-load", BridgeVersion = "0.6.20",
                    EmpireIndex = 1, Turn = 420, SandboxFrame = 2500,
                    WorldWidth = 40, WorldHeight = 24, WorldWrap = true, NumberOfMajorEmpires = 4
                },
                Map = new MapVisionState { HexTilesIncluded = true },
                WondersAndProjects = new WondersAndProjectsState
                {
                    EmpireWideConstructions = new List<EmpireWideConstructionDto>
                    {
                        new()
                        {
                            DefinitionName = "Extension_ArtificialWonder_Era5_BigBen",
                            ParticipationDefinitionName = "Extension_ArtificialWonderParticipation_Era5_BigBen",
                            IsAllocated = true,
                            EmpireIndex = 2,
                            TileIndex = 120,
                            VisibleSiteOnly = true,
                            Status = null
                        }
                    }
                }
            };

            string bonusText = LateSocietyEconomyPanels.FormatNationalProjectBonuses(view, new List<NationalProjectBonusDto> { bonus });
            Assert(bonusText.Contains("projectGuid=9901", StringComparison.Ordinal) &&
                   bonusText.Contains("Extension_NationalProject_SpaceRace_Level1", StringComparison.Ordinal) &&
                   bonusText.Contains("NationalProjectFamily_SpaceRace", StringComparison.Ordinal) &&
                   bonusText.Contains("SuccessfulIterations=`2`[2]", StringComparison.Ordinal) &&
                   bonusText.Contains("BonusMoneyNet=`+15`", StringComparison.Ordinal) &&
                   bonusText.Contains("BonusScienceNet=`+25`", StringComparison.Ordinal),
                $"FormatNationalProjectBonuses missing expected fields:\n{bonusText}");

            string wonders = EnginePanelInspector.InspectPanel(view, "wonders", null);
            string foreignLine = wonders.Split('\n')
                .Single(l => l.Contains("Extension_ArtificialWonder_Era5_BigBen", StringComparison.Ordinal));
            Assert(foreignLine.Contains("Progress=Unknown (foreign row, FoW)", StringComparison.Ordinal) &&
                   !foreignLine.Contains("Eligible:", StringComparison.Ordinal) &&
                   !foreignLine.Contains("Blocked:", StringComparison.Ordinal) &&
                   !foreignLine.Contains("op=\"shared\"", StringComparison.Ordinal) &&
                   !foreignLine.Contains("Extension_ArtificialWonderParticipation_Era5_BigBen", StringComparison.Ordinal),
                $"Foreign EWC row must remain strictly FoW-masked:\n{foreignLine}");
        });

        run("SR07-WC-4: All SR-07 Wonders/Culture files preserve exact line caps, EOLs, zero BOM, balance, and strict purity", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, bool ExpectLf, bool StrictCode)[] files =
            {
                ("src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.cs", 853, false, false),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs", 905, false, false),
                ("src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.SharedEligibility.cs", 150, true, true),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.Osmosis.cs", 150, true, true),
                ("src/HumankindArena.Orchestrator/Tests/SR07WondersCultureTests.cs", 1000, true, false)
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

            foreach (var (rel, cap, expectLf, strictCode) in files)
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
                if (strictCode)
                {
                    string code = StripCommentsAndStrings(text);
                    Assert(!strictForbidden.IsMatch(code), rel + " triggered strict-gate forbidden pattern check.");
                }
            }
        });
    }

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
            throw new InvalidOperationException("SR07WondersCulture assertion failed: " + message);
    }
}
