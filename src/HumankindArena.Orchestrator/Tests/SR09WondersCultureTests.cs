using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using QueueTool = HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-09 Wonders, SharedProject (R20), and CulturalOsmosis (T202/T296) verification suite:
/// - SR09-WC-1: main_T202_osmosis_investor_2turns (MinOsmosis=2) simultaneous TechnologyForSale + unmet-proposer
///   CivicsShakedown across PlayerEventIdentity, OpeningDecisions.Check, MandatoryDecisionService, cultures/events
///   panels, live TurnPromptAssembler routing, and popup-removal stability.
/// - SR09-WC-2: main_T296_manual (MinOsmosis=1) blocked-both-buttons parity, EmpirePreviewChecks
///   OwnsOsmosisEvent / OwnsSaleOsmosisEvent scoping, and passive ScientificOsmosis rejection.
/// - SR09-WC-3: R20 FormatSharedProjectCityEligibility vs QueueTool AlreadyParticipating parity when
///   ParticipatingSettlementGuids lags behind ConstructionQueue, plus L1 own-EWC / NationalProject source pins.
/// - SR09-WC-4: Line caps, exact EOLs, zero BOM, lexical delimiter balance, and strict-gate purity.
/// </summary>
public static class SR09WondersCultureTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR09-WC-1: T202 simultaneous TechnologyForSale + unmet CivicsShakedown satisfy MinOsmosis=2 with distinct hard/optional routing", () =>
        {
            string root = FindRepoRoot();
            var view = BuildBaseView(turn: 202, frame: 800, empireIndex: 0, loadId: "sr09-t202-load");
            view.EraAndCulture.CurrentEraIndex = 4;
            view.EraAndCulture.CurrentFactionName = "Civilization_Era4_OttomanEmpire";
            // Seat 2 intentionally omitted from KnownFameStandings (unmet proposer).
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 0 });
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1 });
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 5101UL, Name = "OsmCityA", Status = "City", MainTerritoryIndex = 12 });
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 5102UL, Name = "OsmCityB", Status = "City", MainTerritoryIndex = 13 });

            string techTok = PlayerEventIdentity.Offer(0, 202, 0, 1, 5101UL, "TechnologyForSale", "Technology_Era4_Gunpowder", string.Empty, "sr09-t202-load");
            string civicTok = PlayerEventIdentity.Offer(0, 202, 1, 2, 5102UL, "CivicsShakedown", "Civics_Economy03", "Civics_Economy03_Choice01", "sr09-t202-load");
            Assert(techTok != civicTok && PlayerEventIdentity.Opaque(techTok) && PlayerEventIdentity.Opaque(civicTok),
                "Simultaneous osmosis offers must produce distinct opaque PlayerEventIds.");

            var techRow = new CulturalOsmosisDto
            {
                IsChoice = true, PlayerEventId = techTok, Receiver = 0, InfluencerEmpireIndex = 1,
                SettlementGuid = 5101UL, TerritoryIndex = 12,
                OsmosisType = "TechnologyForSale", ItemName = "Technology_Era4_Gunpowder", CivicChoiceName = string.Empty,
                EffectsDefinition = "OsmosisEffects_TechnologyForSale", SpyingOsmosis = false,
                PurchaseOrderValid = true, DiscardOrderValid = true,
                AcceptMoneyCost = 640f, AcceptMoneyCostExact = 640m,
                DiscardInfluenceCost = 0f, DiscardInfluenceCostExact = 0m,
                DiscardScienceBoost = 120f, DiscardScienceBoostExact = 120m,
                AcceptFailureFlags = "None", DiscardFailureFlags = "None", DiscardTriggeringGrievanceType = "None"
            };
            var civicRow = new CulturalOsmosisDto
            {
                IsChoice = true, PlayerEventId = civicTok, Receiver = 0, InfluencerEmpireIndex = -1,
                SettlementGuid = 5102UL, TerritoryIndex = 13,
                OsmosisType = "CivicsShakedown", ItemName = "Civics_Economy03", CivicChoiceName = "Civics_Economy03_Choice01",
                EffectsDefinition = "OsmosisEffects_CivicsShakedown", SpyingOsmosis = true,
                PurchaseOrderValid = true, DiscardOrderValid = true,
                AcceptMoneyCost = 0f, AcceptMoneyCostExact = 0m,
                DiscardInfluenceCost = 320f, DiscardInfluenceCostExact = 320m,
                DiscardScienceBoost = 0f, DiscardScienceBoostExact = 0m,
                CivicsPublicOrderPenalty = -10f, CivicsPublicOrderPenaltyExact = -10m,
                AcceptFailureFlags = "Undefined", DiscardFailureFlags = "None", DiscardTriggeringGrievanceType = "OsmosisCivicRefused"
            };
            view.CultureAndCivics.OsmosisListComplete = true;
            view.CultureAndCivics.ActiveOsmosisEvents.Add(techRow);
            view.CultureAndCivics.ActiveOsmosisEvents.Add(civicRow);
            view.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                NotificationId = 500, Turn = 202, FirstSeenTurn = 202, ObservedAtTurn = 202,
                ViewerEmpireIndex = 0, IsNewThisTurn = true,
                Category = "CulturalOsmosisEventTriggered",
                Fields = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["EventType"] = "TechnologyForSale",
                    ["ItemName"] = "Technology_Era4_Gunpowder"
                },
                Summary = "CulturalOsmosisEventTriggered [EventType=TechnologyForSale, ItemName=Technology_Era4_Gunpowder]"
            });

            Assert(PlayerEventIdentity.Scoped(view), "Both met + unmet proposer osmosis offers must pass PlayerEventIdentity.Scoped.");
            var unmet = OpeningDecisions.Check(new SeatConditions
            {
                Seat = 0, Alive = true, Era = 4, Culture = "Civilization_Era4_OttomanEmpire", MinOsmosis = 2
            }, view).ToList();
            Assert(unmet.Count == 0, $"T202 MinOsmosis=2 requirement failed: [{string.Join(", ", unmet)}].");

            var decisions = MandatoryDecisionService.EvaluateAll(view).Where(d => d.Category == "CulturalOsmosis").ToList();
            Assert(decisions.Count == 2, $"Expected 2 CulturalOsmosis decision items, got {decisions.Count}.");
            var techDec = decisions.Single(d => d.ReferenceId == techTok);
            var civicDec = decisions.Single(d => d.ReferenceId == civicTok);
            Assert(!techDec.IsHardEngineLock && techDec.IsAdvisoryOnly &&
                   techDec.DetailedGatePrompt.Contains("Optional this turn", StringComparison.Ordinal),
                $"TechnologyForSale must be optional this turn:\n{techDec.DetailedGatePrompt}");
            Assert(civicDec.IsHardEngineLock && !civicDec.IsAdvisoryOnly &&
                   civicDec.DetailedGatePrompt.Contains("HARD LOCK", StringComparison.Ordinal) &&
                   civicDec.DetailedGatePrompt.Contains("From=unidentified", StringComparison.Ordinal),
                $"Unmet CivicsShakedown must stay HARD LOCK with From=unidentified:\n{civicDec.DetailedGatePrompt}");

            string cultures = EnginePanelInspector.InspectPanel(view, "cultures", null);
            string events = EnginePanelInspector.InspectPanel(view, "events", null);
            Assert(cultures.Contains(techTok, StringComparison.Ordinal) &&
                   cultures.Contains(civicTok, StringComparison.Ordinal) &&
                   cultures.Contains("From=unidentified", StringComparison.Ordinal) &&
                   cultures.Contains("[SPY OSMOSIS]", StringComparison.Ordinal) &&
                   cultures.Contains("grievance=OsmosisCivicRefused", StringComparison.Ordinal) &&
                   !cultures.Contains("grievance=None", StringComparison.Ordinal),
                $"Cultures panel mismatch for T202 dual osmosis:\n{cultures}");
            Assert(events.Contains(techTok, StringComparison.Ordinal) &&
                   events.Contains(civicTok, StringComparison.Ordinal),
                $"Events panel missing T202 osmosis token(s):\n{events}");

            var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(root, "manuals")));
            Assert(prompt.Contains("Check `view_panel(tab=\"events\")` for any current choices and their eventId.", StringComparison.Ordinal) &&
                   !prompt.Contains("PENDING CULTURAL OSMOSIS", StringComparison.Ordinal),
                "Live 0.6.20 notification must route to view_panel(tab=\"events\") without legacy hard-lock bleed onto TechnologyForSale.");

            // Removing the resolved offer leaves the remaining unmet CivicsShakedown token stable.
            view.CultureAndCivics.ActiveOsmosisEvents.Remove(techRow);
            Assert(PlayerEventIdentity.Scoped(view) &&
                   PlayerEventReadings.CanOsmosis(view, civicRow, true) &&
                   ActionAvailabilityEvaluator.EvaluateToolAvailability("resolve_event", view) == (true, "PendingEvent"),
                "Remaining CivicsShakedown must remain actionable after TechnologyForSale closes.");
        });

        run("SR09-WC-2: T296 osmosis preview scoping admits sale/shakedown only and blocked-both-buttons disables resolve_event cleanly", () =>
        {
            var view = BuildBaseView(turn: 296, frame: 1005, empireIndex: 1, loadId: "sr09-t296-load");
            view.EraAndCulture.CurrentEraIndex = 6;
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1 });
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 2 });
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 5201UL, Name = "T296City", Status = "City", MainTerritoryIndex = 15 });

            string techTok = PlayerEventIdentity.Offer(1, 296, 0, 2, 5201UL, "TechnologyForSale", "Technology_Era6_Lasers", string.Empty, "sr09-t296-load");
            var row = new CulturalOsmosisDto
            {
                IsChoice = true, PlayerEventId = techTok, Receiver = 1, InfluencerEmpireIndex = 2,
                SettlementGuid = 5201UL, TerritoryIndex = 15,
                OsmosisType = "TechnologyForSale", ItemName = "Technology_Era6_Lasers", CivicChoiceName = string.Empty,
                EffectsDefinition = "OsmosisEffects_TechnologyForSale", SpyingOsmosis = false,
                PurchaseOrderValid = false, DiscardOrderValid = false,
                AcceptMoneyCost = 900f, AcceptMoneyCostExact = 900m,
                DiscardInfluenceCost = 450f, DiscardInfluenceCostExact = 450m,
                DiscardScienceBoost = 200f, DiscardScienceBoostExact = 200m,
                AcceptFailureFlags = "NotEnoughMoney", DiscardFailureFlags = "NotEnoughInfluence",
                DiscardTriggeringGrievanceType = "None"
            };
            view.CultureAndCivics.OsmosisListComplete = true;
            view.CultureAndCivics.ActiveOsmosisEvents.Add(row);

            var unmet = OpeningDecisions.Check(new SeatConditions { Seat = 1, Alive = true, Era = 6, MinOsmosis = 1 }, view).ToList();
            Assert(unmet.Count == 0, $"T296 MinOsmosis=1 requirement failed: [{string.Join(", ", unmet)}].");
            Assert(EmpirePreviewChecks.OwnsOsmosisEvent(view, techTok) &&
                   EmpirePreviewChecks.OwnsSaleOsmosisEvent(view, techTok) &&
                   !EmpirePreviewChecks.OwnsOsmosisEvent(view, "osmosis:00000000000000000000000000000000") &&
                   !EmpirePreviewChecks.OwnsSaleOsmosisEvent(view, "osmosis:00000000000000000000000000000000"),
                "EmpirePreviewChecks must admit viewer-owned sale osmosis token and reject unknown token.");

            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("resolve_event", view) == (false, "NoVerifiedEventResponse"),
                "Blocked-both-buttons live osmosis must report NoVerifiedEventResponse.");
            string cultures = EnginePanelInspector.InspectPanel(view, "cultures", null);
            string events = EnginePanelInspector.InspectPanel(view, "events", null);
            Assert(cultures.Contains("purchase=blocked (NotEnoughMoney)", StringComparison.Ordinal) &&
                   cultures.Contains("discard=blocked (NotEnoughInfluence)", StringComparison.Ordinal) &&
                   !cultures.Contains("resolve_event(eventId=\"" + techTok, StringComparison.Ordinal) &&
                   events.Contains("No enabled response confirmed.", StringComparison.Ordinal),
                $"Blocked-both-buttons cultures/events mismatch:\nCULTURES:\n{cultures}\nEVENTS:\n{events}");

            // Passive ScientificOsmosis is never a sale preview or actionable offer.
            row.OsmosisType = "ScientificOsmosis";
            Assert(EmpirePreviewChecks.OwnsOsmosisEvent(view, techTok) &&
                   !EmpirePreviewChecks.OwnsSaleOsmosisEvent(view, techTok) &&
                   !ActionAvailabilityEvaluator.IsActionableOsmosis(row, 1, current: true),
                "Passive ScientificOsmosis must be rejected by OwnsSaleOsmosisEvent and IsActionableOsmosis.");
        });

        run("SR09-WC-3: SharedEligibility skips already-queued cities even when ParticipatingSettlementGuids lags + own-EWC L1 pins", () =>
        {
            const string ownDef = "Extension_HolySite_LaggingList";
            const string partDef = "Part_HolySite_LaggingList";
            var view = BuildBaseView(turn: 296, frame: 1120, empireIndex: 1, loadId: "sr09-r20-load");
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 6001UL, Name = "CityQ", Status = "City",
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, ConstructionId = 21UL, DefinitionName = partDef, Category = "EmpireWideConstructionParticipation", TargetTileIndex = -1 }
                },
                ObservedConstructionQueueLength = 1,
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new() { DefinitionName = partDef, Category = "EmpireWideConstructionParticipation", IsSharedParticipation = true, IsAvailable = true, FailureFlags = "None", FullFailureFlags = "None" }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 6002UL, Name = "CityE", Status = "City",
                ConstructionQueue = new List<QueuedConstructionDto>(), ObservedConstructionQueueLength = 0,
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new() { DefinitionName = partDef, Category = "EmpireWideConstructionParticipation", IsSharedParticipation = true, IsAvailable = true, FailureFlags = "None", FullFailureFlags = "None" }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 6003UL, Name = "CityB", Status = "City",
                ConstructionQueue = new List<QueuedConstructionDto>(), ObservedConstructionQueueLength = 0,
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new() { DefinitionName = partDef, Category = "EmpireWideConstructionParticipation", IsSharedParticipation = true, IsAvailable = false, FailureFlags = "SettlementBesieged", FullFailureFlags = "SettlementBesieged|ConstructionInsideBattle" }
                }
            });
            view.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                DefinitionName = ownDef, ParticipationDefinitionName = partDef,
                EmpireIndex = 1, IsAllocated = true, VisibleSiteOnly = false, Status = "Freezed",
                TileIndex = 42, Cost = 800f, CostExact = 800m, Invested = 200f, InvestedExact = 200m,
                ProductionInvestedRatio = 0.25m, InvestedPercent = 0.25f, IsFrozen = true,
                ParticipantsObserved = false, ParticipatingSettlementGuids = new List<ulong>()
            });

            string wonders = EnginePanelInspector.InspectPanel(view, "wonders", null);
            string ownLine = wonders.Split('\n').Single(l => l.Contains(ownDef, StringComparison.Ordinal));
            Assert(ownLine.Contains("Eligible: CityE", StringComparison.Ordinal) &&
                   !ownLine.Contains("CityQ", StringComparison.Ordinal) &&
                   ownLine.Contains("Blocked: 1 city [SettlementBesieged|ConstructionInsideBattle] (CityB)", StringComparison.Ordinal),
                $"SharedEligibility must skip queued CityQ even when ParticipatingSettlementGuids is empty:\n{ownLine}");

            string dupCode = string.Empty;
            try
            {
                QueueTool.MakeQueuePlan(view, "sr09-q-dup", new Dictionary<string, string>
                {
                    ["op"] = "shared", ["cityId"] = "6001", ["item"] = partDef
                }, false);
            }
            catch (QueueTool.QueueInputException ex) { dupCode = ex.Code; }
            Assert(dupCode == "AlreadyParticipating", $"Expected AlreadyParticipating for queued CityQ, got '{dupCode}'.");

            string root = FindRepoRoot();
            string wpSrc = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.WondersProjects.cs"));
            string npSrc = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/NationalProjectFacts.cs"));
            Assert(CountOccurrences(wpSrc, "TryReadOwnEwcProgress(") >= 3 &&
                   npSrc.Contains("TryReadL1NationalProjectInfos", StringComparison.Ordinal),
                "All 3 own-EWC paths must invoke TryReadOwnEwcProgress and NationalProjectFacts must retain L1 read.");
        });

        run("SR09-WC-4: SR-09 Wonders/Culture files pass line caps, EOLs, BOM, balance, and strict purity", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, bool ExpectLf, bool StrictCode)[] files =
            {
                ("src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.SharedEligibility.cs", 150, true, true),
                ("src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.cs", 853, false, false),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs", 905, false, false),
                ("src/HumankindArena.Orchestrator/Tests/SR09WondersCultureTests.cs", 1000, true, false)
            };
            string secretPat = @"\bsk-" + "st-";
            string nullZeroPat = @"\?\?\s*" + "0" + @"(?:\b|m|f|d|L|UL)";
            string negOnePat = @"(?<![><=!])=\s*-" + "1" + @"\b";
            string gvodPat = @"\.GetValueOr" + @"Default\(";
            string emptyCatchPat = @"catch\s*(\([^)]*\))?\s*\{\s*\}";
            var strictForbidden = new Regex(nullZeroPat + "|" + negOnePat + "|" + gvodPat + "|" + emptyCatchPat + "|" + secretPat, RegexOptions.CultureInvariant);

            foreach (var (rel, cap, expectLf, strictCode) in files)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                    rel + " must not contain a UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= cap, $"{rel} exceeded cap ({lines} > {cap}).");
                if (expectLf) Assert(!text.Contains('\r'), rel + " must use pure LF.");
                else Assert(text.Contains("\r\n", StringComparison.Ordinal), rel + " must preserve CRLF.");
                Assert(!Regex.IsMatch(text, secretPat, RegexOptions.CultureInvariant), rel + " contains forbidden secret prefix.");
                var (br, pa, bk) = CheckDelimiterBalance(text);
                Assert(br == 0 && pa == 0 && bk == 0, $"{rel} has unbalanced delimiters ({br}/{pa}/{bk}).");
                if (strictCode)
                    Assert(!strictForbidden.IsMatch(StripCommentsAndStrings(text)), rel + " triggered strict purity.");
            }
        });
    }

    private static int CountOccurrences(string haystack, string needle)
    {
        int count = 0, idx = 0;
        while ((idx = haystack.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += needle.Length;
        }
        return count;
    }

    private static EmpireCompleteHumanView BuildBaseView(int turn, int frame, int empireIndex, string loadId) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "sr09-wc", LoadId = loadId, BridgeVersion = "0.6.20",
            EmpireIndex = empireIndex, Turn = turn, SandboxFrame = frame,
            WorldWidth = 40, WorldHeight = 24, WorldWrap = true, NumberOfMajorEmpires = 4
        },
        Map = new MapVisionState { HexTilesIncluded = true },
        EraAndCulture = new EraAndCultureState { CurrentEraIndex = 4, CurrentFactionName = "Faction_Era4_England" }
    };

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
                if (ch == '{') { if (i + 1 < n && s[i + 1] == '{') i += 2; else { interp.Push((verbatim, br)); br++; i++; return; } }
                else if (ch == '}') { if (i + 1 < n && s[i + 1] == '}') i += 2; else i++; }
                else if (ch == '"') { if (verbatim && i + 1 < n && s[i + 1] == '"') i += 2; else { i++; return; } }
                else if (!verbatim && ch == '\\') i += 2;
                else i++;
            }
        }
        while (i < n)
        {
            char c = s[i];
            if (c == '/' && i + 1 < n && s[i + 1] == '/') { while (i < n && s[i] != '\n') i++; }
            else if (c == '/' && i + 1 < n && s[i + 1] == '*') { i += 2; while (i + 1 < n && !(s[i] == '*' && s[i + 1] == '/')) i++; i += 2; }
            else if ((c == '$' && i + 1 < n && s[i + 1] == '"') ||
                     (c == '$' && i + 2 < n && s[i + 1] == '@' && s[i + 2] == '"') ||
                     (c == '@' && i + 2 < n && s[i + 1] == '$' && s[i + 2] == '"'))
            { bool v = (i + 1 < n && s[i + 1] == '@') || c == '@'; i += v ? 3 : 2; ScanInterp(v); }
            else if (c == '@' && i + 1 < n && s[i + 1] == '"')
            { i += 2; while (i < n) { if (s[i] == '"') { if (i + 1 < n && s[i + 1] == '"') i += 2; else { i++; break; } } else i++; } }
            else if (c == '"' || c == '\'')
            { char q = c; i++; while (i < n) { if (s[i] == '\\') i += 2; else if (s[i] == q) { i++; break; } else i++; } }
            else if (c == '{') { br++; i++; }
            else if (c == '}') { br--; i++; if (interp.Count > 0 && br == interp.Peek().EnterDepth) ScanInterp(interp.Pop().Verbatim); }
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
            throw new InvalidOperationException("SR09WondersCulture assertion failed: " + message);
    }
}
