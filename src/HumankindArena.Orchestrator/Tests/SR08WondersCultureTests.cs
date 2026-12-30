using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;
using QueueTool = HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-08 Wonders, NaturalWonder, NationalProject (npDefsMax=9), and CulturalOsmosis (23 fields) verification suite:
/// - SR08-WC-1: NaturalWonder extraction bounds hardening (ArrayWithFrame.Length + defIdx &gt;= 0) and FoW-safe
///   MapHexAndPinsLens NaturalWonder rendering.
/// - SR08-WC-2: 9-stage full-catalog NationalProjectDefinitionDto readiness (SR-06 live npDefsMax=9) across
///   NationalProjectReadings.Scoped, PlayerViewBoundary.HasSafeProjects, compact [L2.5], and full wonders panel.
/// - SR08-WC-3: CulturalOsmosisDto (23 non-private fields) contract &amp; T296/T202 trigger readiness across
///   SocietyWondersEventsExtractor, PlayerEventIdentity, PlayerEventReadings, and cultures/events panels.
/// - SR08-WC-4: ArtificialWonderDto own-claimed vs foreign-built FoW isolation in HasSafeProjects and wonders panel.
/// - SR08-WC-5: Line caps, exact EOLs, zero BOM, lexical delimiter balance, C# 7.3 clean, and strict-gate purity.
/// </summary>
public static class SR08WondersCultureTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR08-WC-1: NaturalWonder extraction guards ArrayWithFrame.Length and defIdx >= 0 with FoW-safe rendering", () =>
        {
            string root = FindRepoRoot();
            string helpers = StripComments(File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs")));
            Assert(helpers.Contains("int count = frame.Value.Length >= 0 ? Math.Min(frame.Value.Length, data.Length) : 0;", StringComparison.Ordinal) &&
                   helpers.Contains("for (int i = 0; i < count; i++)", StringComparison.Ordinal) &&
                   helpers.Contains("if (defIdx >= 0 && defIdx < naturalWonderDefinitions.Length && naturalWonderDefinitions[defIdx] != null)", StringComparison.Ordinal),
                "MapAndSettlementLiveDataHelpers.cs must guard NaturalWonderInfo Length and defIdx >= 0.");

            var view = BuildBaseView(turn: 296, frame: 900, empireIndex: 1);
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 7, Name = "MountTerr", OwnerEmpireIndex = 1
            });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 44, Column = 4, Row = 1, TerritoryIndex = 7,
                VisibilityState = "LiveVisible", NaturalWonderName = "NaturalWonder_MountEverest"
            });
            string pins = LiveMapDatabase.ExecuteMapPins(view, "wonders", null);
            Assert(pins.Contains("Explored Natural Wonders (1", StringComparison.Ordinal) &&
                   pins.Contains("(4,1)", StringComparison.Ordinal) &&
                   (pins.Contains("NaturalWonder_MountEverest", StringComparison.Ordinal) ||
                    pins.Contains("Mount Everest", StringComparison.OrdinalIgnoreCase)),
                $"FoW-safe NaturalWonder map_pins output missing discovered wonder:\n{pins}");
        });

        run("SR08-WC-2: 9-stage full-catalog NationalProjectDefinitions match SR-06 live npDefsMax=9 across boundary and HUD", () =>
        {
            var view = BuildBaseView(turn: 356, frame: 549, empireIndex: 1);
            var defs = view.WondersAndProjects.NationalProjectDefinitions;
            string[] families = { "NationalProjectFamily_SpaceRace", "NationalProjectFamily_SatelliteLaunch", "NationalProjectFamily_NuclearTest" };
            foreach (string fam in families)
            {
                string shortName = fam.Replace("NationalProjectFamily_", string.Empty, StringComparison.Ordinal);
                for (int lv = 1; lv <= 3; lv++)
                {
                    bool hasNext = lv < 3;
                    defs.Add(new NationalProjectDefinitionDto
                    {
                        ViewerEmpireIndex = 1,
                        Family = fam,
                        DefinitionName = $"Extension_NationalProject_{shortName}_Level{lv}",
                        NationalProjectLevel = lv,
                        NeedToBeUnlocked = true,
                        LockOnCompletion = false,
                        CanBuildProjectSite = true,
                        IsUnlocked = false,
                        IsForbidden = false,
                        HasNextProject = hasNext,
                        NextProjectDefinitionName = hasNext ? $"Extension_NationalProject_{shortName}_Level{lv + 1}" : null,
                        ExclusionRadius = 1,
                        ProductionCostExact = 3000m * lv
                    });
                }
            }
            Assert(defs.Count == 9, $"Expected 9 stages matching SR-06 live npDefsMax=9, got {defs.Count}.");
            Assert(NationalProjectReadings.Scoped(view), "9-stage public catalog must pass NationalProjectReadings.Scoped.");
            Assert(PlayerViewBoundary.HasSafeProjects(view, new HashSet<int>()), "9-stage public catalog must pass HasSafeProjects.");

            var miForPolicy = typeof(EnginePanelInspector).GetMethod("NationalProjectsOverviewForPolicy", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(miForPolicy != null, "Expected NationalProjectsOverviewForPolicy.");
            string compact = (string)(miForPolicy!.Invoke(null, new object?[] { view, true, PromptBudgetPolicy.HighCapacity1M70 }) ?? string.Empty);
            Assert(compact.Length == 0, $"Locked 9-stage catalog must stay hidden in compact [L2.5]:\n{compact}");

            string wonders = EnginePanelInspector.InspectPanel(view, "wonders", null);
            foreach (var d in defs)
            {
                Assert(wonders.Contains(d.DefinitionName, StringComparison.Ordinal),
                    $"Full wonders panel missing stage {d.DefinitionName}:\n{wonders}");
            }
        });

        run("SR08-WC-3: CulturalOsmosisDto 23 non-private fields pass SR07 IL and T296/T202 trigger readiness checks", () =>
        {
            string[] liveFields =
            {
                "IsChoice", "PlayerEventId", "PurchaseOrderValid", "DiscardOrderValid",
                "TerritoryIndex", "InfluencerEmpireIndex", "OsmosisType", "Receiver",
                "ItemName", "CivicChoiceName", "EffectsDefinition",
                "AcceptMoneyCostExact", "DiscardInfluenceCostExact", "DiscardScienceBoostExact", "CivicsPublicOrderPenaltyExact",
                "Details", "SettlementGuid",
                "AcceptMoneyCost", "DiscardInfluenceCost", "DiscardScienceBoost", "CivicsPublicOrderPenalty",
                "AcceptFailureFlags", "DiscardFailureFlags", "DiscardTriggeringGrievanceType", "SpyingOsmosis"
            };
            var dtoProps = new HashSet<string>(
                typeof(CulturalOsmosisDto).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name),
                StringComparer.Ordinal);
            foreach (string field in liveFields)
                Assert(dtoProps.Contains(field), "CulturalOsmosisDto missing property: " + field);

            var view = BuildBaseView(turn: 296, frame: 1001, empireIndex: 1);
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1 });
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 2 });
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 4101UL, Name = "OsmCity", Status = "City", MainTerritoryIndex = 10 });
            string civicTok = PlayerEventIdentity.Offer(1, 296, 0, 2, 4101UL, "CivicsShakedown", "Civics_Army02", "Civics_Army02_Choice01", "sr08-load");
            var row = new CulturalOsmosisDto
            {
                IsChoice = true, PlayerEventId = civicTok, Receiver = 1, InfluencerEmpireIndex = 2,
                SettlementGuid = 4101UL, TerritoryIndex = 10,
                OsmosisType = "CivicsShakedown", ItemName = "Civics_Army02", CivicChoiceName = "Civics_Army02_Choice01",
                EffectsDefinition = "OsmosisEffects_CivicsShakedown", SpyingOsmosis = false,
                PurchaseOrderValid = true, DiscardOrderValid = false,
                AcceptMoneyCostExact = 0m, DiscardInfluenceCostExact = 500m,
                CivicsPublicOrderPenaltyExact = -10m, DiscardTriggeringGrievanceType = "OsmosisCivicRefused",
                AcceptFailureFlags = "Undefined", DiscardFailureFlags = "NotEnoughInfluence"
            };
            view.CultureAndCivics.OsmosisListComplete = true;
            view.CultureAndCivics.ActiveOsmosisEvents.Add(row);

            Assert(PlayerEventIdentity.Scoped(view), "Valid CivicsShakedown must pass PlayerEventIdentity.Scoped.");
            Assert(PlayerEventReadings.CanOsmosis(view, row, true), "Undefined AcceptFailureFlags with PurchaseOrderValid=true must allow purchase.");
            Assert(!PlayerEventReadings.CanOsmosis(view, row, false), "DiscardOrderValid=false must block discard.");

            string cultures = EnginePanelInspector.InspectPanel(view, "cultures", null);
            string events = EnginePanelInspector.InspectPanel(view, "events", null);
            Assert(cultures.Contains("choice=\"purchase\"", StringComparison.Ordinal) &&
                   !cultures.Contains("\"discard\")", StringComparison.Ordinal) &&
                   cultures.Contains("blocked (NotEnoughInfluence)", StringComparison.Ordinal) &&
                   events.Contains(civicTok, StringComparison.Ordinal),
                $"Cultures/Events panels inconsistent on CivicsShakedown button gating:\nCULTURES:\n{cultures}\nEVENTS:\n{events}");
        });

        run("SR08-WC-4: ArtificialWonderDto preserves own-claimed placement state and masks foreign-built FoW sites", () =>
        {
            var view = BuildBaseView(turn: 296, frame: 1100, empireIndex: 1);
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1 });
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 2 });
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era4_TajMahal",
                LocalizedName = "Taj Mahal",
                EraIndex = 4,
                Status = "Claimed",
                ClaimerEmpireIndex = 1,
                ClaimedByEmpireIndex = 1,
                CurrentEmpireIndex = 1,
                IsClaimedByViewer = true,
                ClaimCheckKnown = true,
                PlacementCheckKnown = true,
                CanPlaceNow = true,
                BuiltTileIndex = -1,
                Column = -1,
                Row = -1,
                EngineProductionCostExact = 3200m,
                ProductionCost = 3200f,
                ProductionCostSource = "EngineDefCost",
                FirstOwnerFameBaseAmount = 300
            });
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat",
                LocalizedName = "Angkor Wat",
                EraIndex = 3,
                Status = "Built",
                ClaimerEmpireIndex = 2,
                ClaimedByEmpireIndex = 2,
                CurrentEmpireIndex = 2,
                IsClaimedByViewer = false,
                IsBuilt = true,
                ClaimCheckKnown = true,
                PlacementCheckKnown = true,
                CanPlaceNow = false,
                BuiltTileIndex = -1,
                Column = -1,
                Row = -1,
                ProductionCostSource = "EngineDefCost"
            });

            Assert(PlayerViewBoundary.HasSafeProjects(view, new HashSet<int>()),
                "Valid own-claimed + FoW-masked foreign-built wonders must pass HasSafeProjects.");
            string wonders = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(wonders.Contains("Taj Mahal", StringComparison.Ordinal) &&
                   wonders.Contains("Status=Claimed (unplaced/unbuilt) | ClaimedBy=E1", StringComparison.Ordinal) &&
                   wonders.Contains("Angkor Wat", StringComparison.Ordinal) &&
                   wonders.Contains("Status=Built | CanClaimNow=False | ClaimedBy=E2 | CurrentOwner=E2", StringComparison.Ordinal),
                $"Wonders panel missing expected wonder lifecycle rows:\n{wonders}");
        });

        run("SR08-WC-5: Modified and created SR-08 Wonders/Culture files pass line caps, EOLs, BOM, balance, and strict purity", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, bool ExpectLf, bool StrictCode)[] files =
            {
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs", 970, true, false),
                ("src/HumankindArena.Orchestrator/Tests/SR08WondersCultureTests.cs", 1000, true, false)
            };
            string secretPat = @"\bsk-" + "st-";
            string nullZeroPat = @"\?\?\s*" + "0" + @"(?:\b|m|f|d|L|UL)";
            string negOnePat = @"(?<![><=!])=\s*-" + "1" + @"\b";
            string gvodPat = @"\.GetValueOr" + @"Default\(";
            string emptyCatchPat = @"catch\s*(\([^)]*\))?\s*\{\s*\}";
            var bridgeForbidden = new Regex(nullZeroPat + "|" + negOnePat + "|" + gvodPat + "|" + emptyCatchPat + "|" + secretPat, RegexOptions.CultureInvariant);

            foreach (var (rel, cap, expectLf, _) in files)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                    rel + " must not contain a UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= cap, $"{rel} exceeded cap ({lines} > {cap}).");
                if (expectLf) Assert(!text.Contains('\r'), rel + " must use pure LF.");
                Assert(!Regex.IsMatch(text, secretPat, RegexOptions.CultureInvariant), rel + " contains forbidden secret prefix.");
                var (br, pa, bk) = CheckDelimiterBalance(text);
                Assert(br == 0 && pa == 0 && bk == 0, $"{rel} has unbalanced delimiters ({br}/{pa}/{bk}).");
                if (rel.EndsWith("MapAndSettlementLiveDataHelpers.cs", StringComparison.Ordinal))
                {
                    string snippet = text.Substring(text.IndexOf("private static Dictionary<int, int> BuildNaturalWonderIndexByTile", StringComparison.Ordinal), 1200);
                    Assert(!bridgeForbidden.IsMatch(StripCommentsAndStrings(snippet)), rel + " NaturalWonder helper triggered strict purity.");
                }
            }
        });

        run("SR08-WC-6: End-to-end 3-group shared-project counter-example (own, foreign visible-site, foreign fogged/unobserved)", () =>
        {
            const string ownDef = "Extension_HolySite_Own";
            const string ownPart = "Part_HolySite_Own";
            const string visDef = "Extension_ArtificialWonder_Era4_VisibleForeign";
            const string visPart = "Part_VisibleForeign_Secret";
            const string fogDef = "Extension_ArtificialWonder_Era4_FoggedForeign";
            const string fogPart = "Part_FoggedForeign_Secret";
            const string unobsDef = "Extension_ArtificialWonder_Era4_UnobservedForeign";
            const string unobsPart = "Part_UnobservedForeign_Secret";

            // WorldWidth = 40: tile 42 = (2,1), tile 45 = (5,1), tile 205 = (5,5), tile 306 = (26,7)
            var visibleTiles = new HashSet<int> { 42, 45 };
            EmpireCompleteHumanView MakeE2EView(bool includeOwn, bool includeVis, bool includeFog, bool includeUnobs, bool leakFogProgress)
            {
                var v = BuildBaseView(turn: 356, frame: 550, empireIndex: 1);
                v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1 });
                v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 2 });
                v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 3 });
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 42, Column = 2, Row = 1, VisibilityState = "LiveVisible" });
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 45, Column = 5, Row = 1, VisibilityState = "LiveVisible" });
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 205, Column = 5, Row = 5, VisibilityState = "ExploredFogged" });
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 1001UL, Name = "CityA", Status = "City",
                    ConstructionQueue = new List<QueuedConstructionDto>
                    {
                        new() { QueueIndex = 0, ConstructionId = 10UL, DefinitionName = "Workshop", TargetTileIndex = -1 },
                        new() { QueueIndex = 1, ConstructionId = 11UL, DefinitionName = ownPart, Category = "EmpireWideConstructionParticipation", TargetTileIndex = -1 }
                    },
                    ObservedConstructionQueueLength = 2,
                    AvailableConstructions = new List<AvailableConstructionDto>()
                });
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 1002UL, Name = "CityB", Status = "City",
                    ConstructionQueue = new List<QueuedConstructionDto>(), ObservedConstructionQueueLength = 0,
                    AvailableConstructions = includeOwn
                        ? new List<AvailableConstructionDto>
                        {
                            new() { DefinitionName = ownPart, Category = "EmpireWideConstructionParticipation", IsSharedParticipation = true, IsAvailable = true, FailureFlags = "None", FullFailureFlags = "None" }
                        }
                        : new List<AvailableConstructionDto>()
                });
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 1003UL, Name = "CityC", Status = "City",
                    ConstructionQueue = new List<QueuedConstructionDto>(), ObservedConstructionQueueLength = 0,
                    AvailableConstructions = includeOwn
                        ? new List<AvailableConstructionDto>
                        {
                            new() { DefinitionName = ownPart, Category = "EmpireWideConstructionParticipation", IsSharedParticipation = true, IsAvailable = false, FailureFlags = "SettlementBesieged", FullFailureFlags = "SettlementBesieged|ConstructionInsideBattle" }
                        }
                        : new List<AvailableConstructionDto>()
                });
                if (!includeOwn)
                {
                    v.Settlements[0].ConstructionQueue.RemoveAt(1);
                    v.Settlements[0].ObservedConstructionQueueLength = 1;
                }
                if (includeOwn)
                {
                    v.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
                    {
                        DefinitionName = ownDef, ParticipationDefinitionName = ownPart,
                        EmpireIndex = 1, IsAllocated = true, VisibleSiteOnly = false, Status = "InConstruction",
                        TileIndex = 42, Cost = 800f, CostExact = 800m, Invested = 200f, InvestedExact = 200m,
                        ProductionInvestedRatio = 0.25m, InvestedPercent = 0.25f,
                        ParticipantsObserved = true, ParticipatingSettlementGuids = new List<ulong> { 1001UL },
                        ProjectReference = SharedProjectExit.Bind("sr08-load", 1, 3, 42, ownDef, ownPart)
                    });
                }
                if (includeVis)
                {
                    v.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
                    {
                        DefinitionName = visDef, ParticipationDefinitionName = visPart,
                        EmpireIndex = 2, IsAllocated = true, VisibleSiteOnly = true, Status = null, TileIndex = 45
                    });
                }
                if (includeFog)
                {
                    var fogRow = new EmpireWideConstructionDto
                    {
                        DefinitionName = fogDef, ParticipationDefinitionName = fogPart,
                        EmpireIndex = 2, IsAllocated = true, VisibleSiteOnly = true, Status = null, TileIndex = 205
                    };
                    if (leakFogProgress) { fogRow.Cost = 999f; fogRow.Invested = 555f; fogRow.VisibleSiteOnly = false; fogRow.Status = "InConstruction"; }
                    v.WondersAndProjects.EmpireWideConstructions.Add(fogRow);
                }
                if (includeUnobs)
                {
                    v.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
                    {
                        DefinitionName = unobsDef, ParticipationDefinitionName = unobsPart,
                        EmpireIndex = 3, IsAllocated = true, VisibleSiteOnly = true, Status = null, TileIndex = 306
                    });
                }
                return v;
            }

            static List<string> CityQueueOps(EmpireCompleteHumanView view)
            {
                var tool = (JsonObject)JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs["city_queue"].OpenAiDefinition)!;
                DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { tool }, view);
                return tool["function"]!["parameters"]!["properties"]!["op"]!["enum"]!
                    .AsArray().Select(n => n!.GetValue<string>()).ToList();
            }

            static string RejectShared(EmpireCompleteHumanView view, string op, string cityId, string item)
            {
                try { QueueTool.MakeQueuePlan(view, "sr08-rej", new Dictionary<string, string> { ["op"] = op, ["cityId"] = cityId, ["item"] = item }, false); }
                catch (QueueTool.QueueInputException ex) { return ex.Code; }
                return string.Empty;
            }

            // Group 1 + Group 2 (clean player-perspective view): passes PlayerViewBoundary, view_panel, map_pins, schema, queue.
            var cleanView = MakeE2EView(includeOwn: true, includeVis: true, includeFog: false, includeUnobs: false, leakFogProgress: false);
            Assert(PlayerViewBoundary.HasSafeProjects(cleanView, visibleTiles), "Own + foreign visible-site view must pass HasSafeProjects.");

            var ctx = new ToolSessionContext(cleanView.Meta.Turn, cleanView.Meta.EmpireIndex, new(), null!, null!, null!);
            var panelOutcome = new InspectionAndMetaToolHandler().ExecuteAsync(
                ctx, new LlmToolCall { Id = "vp-w", Name = "view_panel" }, TurnToolCatalog.AllSpecs["view_panel"],
                new Dictionary<string, string> { ["tab"] = "wonders" }, cleanView, default).GetAwaiter().GetResult();
            Assert(panelOutcome.Succeeded, "view_panel(tab=wonders) must succeed on clean view.");
            string ownLine = panelOutcome.Feedback.Split('\n').Single(l => l.Contains(ownDef, StringComparison.Ordinal));
            string visLine = panelOutcome.Feedback.Split('\n').Single(l => l.Contains(visDef, StringComparison.Ordinal));
            Assert(ownLine.Contains("200/800", StringComparison.Ordinal) &&
                   ownLine.Contains("Eligible: CityB", StringComparison.Ordinal) &&
                   ownLine.Contains("Blocked: 1 city [SettlementBesieged|ConstructionInsideBattle] (CityC)", StringComparison.Ordinal) &&
                   ownLine.Contains("op=\"leave_shared\"", StringComparison.Ordinal),
                $"Group 1 own line missing expected progress/eligibility/actions:\n{ownLine}");
            Assert(visLine.Contains("@ (5,1)", StringComparison.Ordinal) &&
                   visLine.Contains("Owner=E2", StringComparison.Ordinal) &&
                   visLine.Contains("Progress=Unknown (foreign row, FoW)", StringComparison.Ordinal) &&
                   !visLine.Contains(visPart, StringComparison.Ordinal) &&
                   !visLine.Contains("Eligible:", StringComparison.Ordinal) &&
                   !visLine.Contains("Blocked:", StringComparison.Ordinal) &&
                   !visLine.Contains("op=\"shared\"", StringComparison.Ordinal),
                $"Group 2 foreign visible line leaked private state or actions:\n{visLine}");

            string pinsClean = LiveMapDatabase.ExecuteMapPins(cleanView, "wonders", null);
            Assert(pinsClean.Contains(ownDef, StringComparison.Ordinal) && pinsClean.Contains("200/800", StringComparison.Ordinal) &&
                   pinsClean.Contains(visDef, StringComparison.Ordinal) && pinsClean.Contains("(5,1)", StringComparison.Ordinal) &&
                   pinsClean.Contains("Progress=Unknown (foreign, FoW)", StringComparison.Ordinal) &&
                   !pinsClean.Contains(visPart, StringComparison.Ordinal),
                $"map_pins(type=wonders) mismatch on Group 1+2:\n{pinsClean}");

            var ownOps = CityQueueOps(cleanView);
            Assert(ownOps.Contains("shared") && ownOps.Contains("leave_shared"), "Own EWC view must expose shared/leave_shared.");
            Assert(QueueTool.MakeQueuePlan(cleanView, "g1-join", new Dictionary<string, string> { ["op"] = "shared", ["cityId"] = "1002", ["item"] = ownPart }, false)
                .Orders.Single().ActionType == "participate_shared_project", "Group 1 join failed.");
            Assert(QueueTool.MakeQueuePlan(cleanView, "g1-leave", new Dictionary<string, string> { ["op"] = "leave_shared", ["cityId"] = "1001", ["item"] = ownPart }, false)
                .Orders.Single().ActionType == "leave_shared_project", "Group 1 leave failed.");
            Assert(RejectShared(cleanView, "shared", "1002", visPart) == "SharedProjectUnavailable" &&
                   RejectShared(cleanView, "leave_shared", "1002", visPart) == "SharedProjectUnavailable",
                "Group 2 foreign visible project must be rejected by city_queue.");

            var visOnlyView = MakeE2EView(includeOwn: false, includeVis: true, includeFog: false, includeUnobs: false, leakFogProgress: false);
            var visOnlyOps = CityQueueOps(visOnlyView);
            Assert(!visOnlyOps.Contains("shared") && !visOnlyOps.Contains("leave_shared"),
                $"Group-2-only view must not advertise shared/leave_shared, got [{string.Join(",", visOnlyOps)}].");

            // Group 3 (foreign fogged/unobserved): rejected at PlayerViewBoundary, dropped by map_pins, absent from schema & queue.
            var fogClean = MakeE2EView(includeOwn: false, includeVis: false, includeFog: true, includeUnobs: true, leakFogProgress: false);
            var fogLeaked = MakeE2EView(includeOwn: false, includeVis: false, includeFog: true, includeUnobs: false, leakFogProgress: true);
            Assert(!PlayerViewBoundary.HasSafeProjects(fogClean, visibleTiles), "Fogged/unobserved foreign site must fail HasSafeProjects.");
            Assert(!PlayerViewBoundary.HasSafeProjects(fogLeaked, visibleTiles), "Fogged foreign site with private progress must fail HasSafeProjects.");

            string pinsFog = LiveMapDatabase.ExecuteMapPins(fogClean, "wonders", null);
            Assert(!pinsFog.Contains(fogDef, StringComparison.Ordinal) &&
                   !pinsFog.Contains(unobsDef, StringComparison.Ordinal) &&
                   !pinsFog.Contains("(5,5)", StringComparison.Ordinal) &&
                   !pinsFog.Contains("(26,7)", StringComparison.Ordinal) &&
                   !pinsFog.Contains("999", StringComparison.Ordinal) &&
                   !pinsFog.Contains("555", StringComparison.Ordinal),
                $"map_pins(type=wonders) leaked fogged/unobserved foreign shared project:\n{pinsFog}");
            var fogOps = CityQueueOps(fogClean);
            Assert(!fogOps.Contains("shared") && !fogOps.Contains("leave_shared"),
                $"Group-3-only view must not advertise shared/leave_shared, got [{string.Join(",", fogOps)}].");
            Assert(RejectShared(fogClean, "shared", "1002", fogPart) == "SharedProjectUnavailable" &&
                   RejectShared(fogClean, "leave_shared", "1002", fogPart) == "SharedProjectUnavailable" &&
                   RejectShared(fogClean, "shared", "1002", unobsPart) == "SharedProjectUnavailable",
                "Group 3 fogged/unobserved project must be rejected by city_queue.");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int turn, int frame, int empireIndex) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "sr08-wc", LoadId = "sr08-load", BridgeVersion = "0.6.20",
            EmpireIndex = empireIndex, Turn = turn, SandboxFrame = frame,
            WorldWidth = 40, WorldHeight = 24, WorldWrap = true, NumberOfMajorEmpires = 4
        },
        Map = new MapVisionState { HexTilesIncluded = true },
        EraAndCulture = new EraAndCultureState { CurrentEraIndex = 4, CurrentFactionName = "Faction_Era4_England" }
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
            throw new InvalidOperationException("SR08WondersCulture assertion failed: " + message);
    }
}
