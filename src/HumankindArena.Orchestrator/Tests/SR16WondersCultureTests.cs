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
/// SR-16 R09 HighCapacity1M70 view_panel forwarding audit:
/// - SR16-WC-1: PanelInspectorCore.cs forwards highCapacity to research, cultures, economy, cities,
///   messages, and military; InspectionAndMetaToolHandler.ViewPanel.cs forwards highCapacity: true
///   to 8-arg InspectPanel, LiveLateTelemetryPanel.ReadLateTelemetry, ResearchGroups, and
///   DiplomaticMailbox.Groups while keeping legacy 7-arg default false and ProgressionAndSocietyPanels.cs at 905L.
/// - SR16-WC-2: InspectPanel(..., highCapacity: true) unclips research (locked menu >12, upcoming >24,
///   era:N >6), cultures (shared-cooldown >8), economy (>10 named settlement modifiers), and cities
///   (>15 catalog items and >6 placement candidates), while 3-arg default and highCapacity: false
///   preserve legacy caps.
/// - SR16-WC-3: wonders, civics, and diplomacy render full lists under highCapacity: true with zero row
///   clipping (12 wonders, 12 civics, 12 major relations), and military battle:812 (35/35) &amp; air (5/5)
///   plus messages (>8) remain unclipped.
/// - SR16-WC-4: Line caps, exact EOLs (CRLF vs LF), zero BOM, lexical balance, and strict purity.
/// </summary>
public static class SR16WondersCultureTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR16-WC-1 (R09): PanelInspectorCore and ViewPanel forward highCapacity to all view_panel tabs", () =>
        {
            string root = FindRepoRoot();
            string inspector = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Panels/PanelInspectorCore.cs"), Encoding.UTF8);
            string viewPanel = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.ViewPanel.cs"), Encoding.UTF8);

            Assert(inspector.Contains("highCapacity: false);", StringComparison.Ordinal),
                "7-arg InspectPanel overload must preserve highCapacity: false default.");
            Assert(inspector.Contains("RenderResearchPanelForHighCap(view, targetId)", StringComparison.Ordinal),
                "research tab must route highCapacity through RenderResearchPanelForHighCap.");
            Assert(inspector.Contains("RenderCulturesPanelForHighCap(view, targetId)", StringComparison.Ordinal),
                "cultures tab must route highCapacity through RenderCulturesPanelForHighCap.");
            Assert(inspector.Contains("RenderEconomyPanel(view, liveRules, highCapacity: highCapacity)", StringComparison.Ordinal),
                "economy tab must forward highCapacity to RenderEconomyPanel.");
            Assert(inspector.Contains("RenderCitiesPanelWithHudLegend(view, targetId, matchRules, highCapacity)", StringComparison.Ordinal) &&
                   inspector.Contains("RenderCitiesPanel(view, cityQuery, sectionFilter, compactMode, pageNumber, matchRules, highCapacity)", StringComparison.Ordinal),
                "cities/settlements tab must forward highCapacity through RenderCitiesPanelWithHudLegend.");
            Assert(inspector.Contains("DiplomaticMailbox.Render(view, targetId, prompt: false, reportPages: null, promptChars: null, pageSize: null, highCapacity: highCapacity)", StringComparison.Ordinal),
                "messages tab must forward highCapacity to DiplomaticMailbox.Render.");
            Assert(inspector.Contains("RenderMilitaryPanel(view, targetId, highCapacity: highCapacity)", StringComparison.Ordinal),
                "military tab must forward highCapacity to RenderMilitaryPanel.");

            Assert(viewPanel.Contains("LiveLateTelemetryPanel.ReadLateTelemetry(view, tab!.Trim(), targetId!.Trim(), args." + "GetValue" + "OrDefault(\"page\"), ResolvePanelHighCapacity(ctx))", StringComparison.Ordinal),
                "ViewPanel.cs must forward ResolvePanelHighCapacity(ctx) to LiveLateTelemetryPanel.ReadLateTelemetry.");
            Assert(viewPanel.Contains("EnginePanelInspector.ResearchGroups(view, selection, pageSize: null, highCapacity: highCapacity)", StringComparison.Ordinal),
                "ViewPanel.cs must forward highCapacity to ResearchGroups.");
            Assert(viewPanel.Contains("DiplomaticMailbox.Groups(view, selection, pageSize: null, highCapacity: highCapacity)", StringComparison.Ordinal),
                "ViewPanel.cs must forward highCapacity to DiplomaticMailbox.Groups.");
            Assert(viewPanel.Contains("panelMatchRules, panelLiveRules, highCapacity: true)", StringComparison.Ordinal),
                "ViewPanel.cs must invoke 8-arg InspectPanel with highCapacity: true.");
        });

        run("SR16-WC-2 (R09): highCapacity:true unclips research, cultures, economy, and cities while legacy stays capped", () =>
        {
            // Research: >12 locked selectable menu + >24 upcoming locked techs + era:N >6.
            var techView = BuildBaseView(turn: 80, frame: 200, seat: 0, w: 40, h: 20, era: 1);
            techView.Meta.BridgeVersion = "0.6.18";
            techView.Technology.QueueObserved = true;
            techView.Technology.QueueViewerEmpireIndex = 0;
            techView.Technology.QueueSource = ResearchVisibility.Department;
            techView.Technology.ResearchNetExact = 30m;
            for (int i = 0; i < 30; i++)
            {
                techView.Technology.AllTechnologies.Add(new TechnologyNodeDto
                {
                    DefinitionName = $"Technology_Era1_Lock{i:D2}",
                    LocalizedName = $"Lock{i:D2}",
                    EraIndex = 1,
                    State = "LockedByTechnology",
                    IsInQueue = false,
                    CostExact = 100m + i
                });
            }
            string rDef = EnginePanelInspector.InspectPanel(techView, "research", null);
            string rHi = EnginePanelInspector.InspectPanel(techView, "research", null, null, null, null, null, highCapacity: true);
            Assert(rDef.Contains("; +18 more", StringComparison.Ordinal) && rDef.Contains("up to 24", StringComparison.Ordinal),
                $"Legacy research panel must keep 12/24 caps:\n{rDef}");
            Assert(!rHi.Contains("; +18 more", StringComparison.Ordinal) &&
                   rHi.Contains("all 30; use era:N for all", StringComparison.Ordinal) &&
                   rHi.Contains("Technology_Era1_Lock29", StringComparison.Ordinal),
                $"highCapacity:true research panel must show all 30 locked & upcoming techs:\n{rHi}");

            string rEraDef = EnginePanelInspector.InspectPanel(techView, "research", "era:1");
            string rEraHi = EnginePanelInspector.InspectPanel(techView, "research", "era:1", null, null, null, null, highCapacity: true);
            Assert(rEraDef.Contains("page 1/", StringComparison.Ordinal) && !rEraDef.Contains("Technology_Era1_Lock29", StringComparison.Ordinal),
                $"Legacy research era:1 must paginate:\n{rEraDef}");
            Assert(rEraHi.Contains("page 1/1", StringComparison.Ordinal) && rEraHi.Contains("Technology_Era1_Lock29", StringComparison.Ordinal),
                $"highCapacity:true research era:1 must return all 30 matches on page 1/1:\n{rEraHi}");

            // Cultures: >8 shared-cooldown affinity targets.
            var cultView = BuildBaseView(turn: 40, frame: 201, seat: 0, w: 40, h: 20, era: 1);
            cultView.EraAndCulture.AffinityOrientation = "Builder";
            var set = new AffinityChoiceSet { ViewerEmpireIndex = 0, Turn = 40, SandboxFrame = 201, Ability = AffinityChoices.Builder };
            for (int i = 0; i < 10; i++)
            {
                ulong id = (ulong)(201 + i);
                cultView.Settlements.Add(new SettlementCompleteState { SettlementGuid = id, Name = $"Build{i}", Status = "City" });
                set.Targets.Add(new AffinityChoice
                {
                    TargetId = id, FailureFlags = "ActionNotReady", ToggledOn = false,
                    CooldownTurns = 3, ActiveDurationMaximum = 5, CooldownDuration = 4
                });
            }
            cultView.EraAndCulture.AffinityTargets = set;
            string cDef = EnginePanelInspector.InspectPanel(cultView, "cultures", null);
            string cHi = EnginePanelInspector.InspectPanel(cultView, "cultures", null, null, null, null, null, highCapacity: true);
            Assert(cDef.Contains(", +2 more", StringComparison.Ordinal), $"Legacy cultures panel must show +2 more:\n{cDef}");
            Assert(!cHi.Contains(", +2 more", StringComparison.Ordinal) && cHi.Contains("210", StringComparison.Ordinal),
                $"highCapacity:true cultures panel must list all 10 targets:\n{cHi}");

            // Economy (legacy breakdown path <0.6.19): >10 named settlement modifiers.
            var ecoView = BuildBaseView(turn: 120, frame: 202, seat: 0, w: 40, h: 20, era: 3);
            ecoView.Meta.BridgeVersion = "0.6.18";
            ecoView.Economy.MoneyStockExact = 500m;
            ecoView.Economy.MoneyNetExact = 120m;
            ecoView.Economy.MoneyBreakdown = new List<PropertyBreakdownLineDto>();
            for (int i = 0; i < 14; i++)
            {
                ecoView.Economy.MoneyBreakdown.Add(new PropertyBreakdownLineDto
                {
                    SourceType = "Settlement",
                    Operation = "Add",
                    Label = $"CityMod{i:D2}",
                    DescriptorName = $"SettlementMod_{i:D2}",
                    GainExact = 14 - i,
                    Gain = 14 - i
                });
            }
            string eDef = EnginePanelInspector.InspectPanel(ecoView, "economy", null);
            string eHi = EnginePanelInspector.InspectPanel(ecoView, "economy", null, null, null, null, null, highCapacity: true);
            string eDefLine = eDef.Split('\n').FirstOrDefault(l => l.Contains("Empire Money Ledger Breakdown", StringComparison.Ordinal)) ?? string.Empty;
            string eHiLine = eHi.Split('\n').FirstOrDefault(l => l.Contains("Empire Money Ledger Breakdown", StringComparison.Ordinal)) ?? string.Empty;
            Assert(eDefLine.Contains("CityMod00", StringComparison.Ordinal) &&
                   eDefLine.Contains(", +4 more", StringComparison.Ordinal) &&
                   !eDefLine.Contains("CityMod13", StringComparison.Ordinal),
                $"Legacy economy ledger line must cap named settlement modifiers at 10:\n{eDefLine}");
            Assert(eHiLine.Contains("CityMod00", StringComparison.Ordinal) &&
                   eHiLine.Contains("CityMod13", StringComparison.Ordinal) &&
                   !eHiLine.Contains(", +4 more", StringComparison.Ordinal),
                $"highCapacity:true economy ledger line must show all 14 named settlement modifiers:\n{eHiLine}");

            // Economy (live 0.6.20 PlayerLedger path): >6 military upkeep formations.
            var ecoLive = BuildBaseView(turn: 120, frame: 204, seat: 0, w: 40, h: 20, era: 3);
            ecoLive.Economy.MoneyStockExact = 500m;
            ecoLive.Economy.MoneyNetExact = 20m;
            for (int i = 0; i < 9; i++)
            {
                ecoLive.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = (ulong)(600 + i),
                    OwnerEmpireIndex = 0,
                    UnitsTotalCount = 1,
                    Column = i,
                    Row = 1,
                    UpkeepExact = 20m - i
                });
            }
            string eLiveDef = EnginePanelInspector.InspectPanel(ecoLive, "economy", null);
            string eLiveHi = EnginePanelInspector.InspectPanel(ecoLive, "economy", null, null, null, null, null, highCapacity: true);
            Assert(eLiveDef.Contains("600", StringComparison.Ordinal) && !eLiveDef.Contains("608", StringComparison.Ordinal),
                $"Legacy live economy panel must cap top military upkeep at 6:\n{eLiveDef}");
            Assert(eLiveHi.Contains("600", StringComparison.Ordinal) && eLiveHi.Contains("608", StringComparison.Ordinal),
                $"highCapacity:true live economy panel must list all 9 upkeep formations:\n{eLiveHi}");

            // Cities: >15 catalog items and >6 valid placement candidates.
            var cityView = BuildBaseView(turn: 130, frame: 203, seat: 0, w: 40, h: 20, era: 3);
            var city = new SettlementCompleteState { SettlementGuid = 501UL, Name = "CapCity", Status = "City", IsAbleToProduce = true };
            for (int i = 0; i < 18; i++)
            {
                var item = new AvailableConstructionDto
                {
                    DefinitionName = $"District_Test_{i:D2}",
                    LocalizedName = $"Test District {i:D2}",
                    Category = "District",
                    IsAvailable = true,
                    IsPositionable = true,
                    ProductionCostExact = 50m + i
                };
                if (i == 0)
                {
                    item.ValidPlacementTilesTotalCount = 9;
                    item.ValidPlacementTiles = Enumerable.Range(1, 9)
                        .Select(k => new DistrictPlacementOptionDto { TileIndex = 40 + k, Column = k, Row = 1 })
                        .ToList();
                }
                else
                {
                    item.ValidPlacementTilesTotalCount = 1;
                    item.ValidPlacementTiles = new()
                    {
                        new DistrictPlacementOptionDto { TileIndex = 80 + i, Column = i % 40, Row = 2 }
                    };
                }
                city.AvailableConstructions.Add(item);
            }
            cityView.Settlements.Add(city);
            string sDef = EnginePanelInspector.InspectPanel(cityView, "cities", "501:catalog:p1");
            string sHi = EnginePanelInspector.InspectPanel(cityView, "cities", "501:catalog:p1", null, null, null, null, highCapacity: true);
            Assert(!sDef.Contains("District_Test_17", StringComparison.Ordinal) && !sDef.Contains("(9,1)", StringComparison.Ordinal),
                $"Legacy cities catalog must keep 15-item page / 6-candidate caps:\n{sDef}");
            Assert(sHi.Contains("District_Test_17", StringComparison.Ordinal) && sHi.Contains("(9,1)", StringComparison.Ordinal),
                $"highCapacity:true cities catalog must show all 18 items and 9 placement candidates:\n{sHi}");
        });

        run("SR16-WC-3 (R09): wonders, civics, diplomacy, messages, and military stay unclipped under highCapacity:true", () =>
        {
            var view = BuildBaseView(turn: 220, frame: 300, seat: 0, w: 80, h: 20, era: 4);
            view.Diplomacy.GrievanceViewerEmpireIndex = 0;
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 0, EmpireName = "Self", CurrentFactionName = "Faction_Self", EraIndex = 4 });
            for (int i = 0; i < 12; i++)
            {
                view.Meta.KnownFameStandings.Add(new FameStandingDto
                {
                    EmpireIndex = i + 1,
                    EmpireName = $"PeerEmpire{i:D2}",
                    CurrentFactionName = $"Faction_{i:D2}",
                    EraIndex = 3
                });
                view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
                {
                    DefinitionName = $"Wonder_Test_{i:D2}",
                    LocalizedName = $"Wonder {i:D2}",
                    EraIndex = 1 + (i % 4),
                    Status = "Unclaimed",
                    ClaimedByEmpireIndex = null,
                    CanClaimNow = true,
                    ClaimCheckKnown = true
                });
                view.CultureAndCivics.Civics.Add(new CivicStateDto
                {
                    DefinitionName = $"Civics_Test_{i:D2}",
                    LocalizedName = $"Civic {i:D2}",
                    Status = "Available",
                    CanEnactNow = true
                });
                view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
                {
                    OtherEmpireIndex = i + 1,
                    OtherEmpireName = $"PeerEmpire{i:D2}",
                    OtherFactionName = $"Faction_{i:D2}",
                    OtherEraIndex = 3,
                    OtherIsAlive = true,
                    IsFullyKnown = true,
                    DiplomaticState = "Peace"
                });
                view.IncomingTelegrams.Add(new DiplomaticTelegramDto
                {
                    MailboxEmpireIndex = 0,
                    MailboxLoadId = view.Meta.LoadId,
                    TelegramId = 1000L + i,
                    Turn = 219,
                    SenderEmpireIndex = i + 1,
                    SenderEmpireName = $"PeerEmpire{i:D2}",
                    RecipientEmpireIndex = 0,
                    Subject = $"Msg{i:D2}",
                    Message = $"Hello {i:D2}"
                });
            }

            string wHi = EnginePanelInspector.InspectPanel(view, "wonders", null, null, null, null, null, highCapacity: true);
            string cvHi = EnginePanelInspector.InspectPanel(view, "civics", "all", null, null, null, null, highCapacity: true);
            string dHi = EnginePanelInspector.InspectPanel(view, "diplomacy", null, null, null, null, null, highCapacity: true);
            string mDef = EnginePanelInspector.InspectPanel(view, "messages", null);
            string mHi = EnginePanelInspector.InspectPanel(view, "messages", null, null, null, null, null, highCapacity: true);

            Assert(Enumerable.Range(0, 12).All(i => wHi.Contains($"Wonder_Test_{i:D2}", StringComparison.Ordinal)),
                $"wonders tab clipped under highCapacity:true:\n{wHi}");
            Assert(Enumerable.Range(0, 12).All(i => cvHi.Contains($"Civics_Test_{i:D2}", StringComparison.Ordinal)),
                $"civics tab clipped under highCapacity:true:\n{cvHi}");
            Assert(Enumerable.Range(0, 12).All(i => dHi.Contains($"PeerEmpire{i:D2}", StringComparison.Ordinal)),
                $"diplomacy tab clipped under highCapacity:true:\n{dHi}");
            Assert(!mDef.Contains("Msg00", StringComparison.Ordinal) && mHi.Contains("Msg00", StringComparison.Ordinal) && mHi.Contains("Msg11", StringComparison.Ordinal),
                $"messages tab must stay capped at 8 (newest) on legacy default and show all 12 under highCapacity:true.\nDef:\n{mDef}\nHi:\n{mHi}");

            // Military battle:812 (35/35) & air (5/5) remain unclipped under highCapacity:true.
            var b = new BattleCompleteState
            {
                BattleGuid = 812UL, AttackerEmpireIndex = 0, DefenderEmpireIndex = 1,
                BattleState = "Confirmation", BattleTileIndex = 6, BattleColumn = 6, BattleRow = 0,
                ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 0, ViewerRole = "Attacker", OwnGroupRole = "Attacker", OwnContenderVerified = true, BattleState = "Confirmation" },
                Report = new BattleReportDto { Available = true },
                Reinforcements = new List<BattleReinforcementDto>()
            };
            view.Military.ActiveBattles.Add(b);
            foreach (int i in Enumerable.Range(1, 35))
            {
                ulong id = (ulong)(4000 + i);
                view.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = id, OwnerEmpireIndex = 0, TileIndex = i });
                b.Reinforcements.Add(new BattleReinforcementDto
                {
                    ArmyGuid = id, EmpireIndex = 0, TileIndex = i, OwnCandidate = true,
                    CanJoinHere = false, IsVisibleToViewer = true,
                    DirectJoinFailure = new EngineFlags { EnumType = "BattleReinforcementFailureFlags", MaskHex = "0x1", Names = new[] { "InvalidPosition" } }
                });
            }
            string bHi = EnginePanelInspector.InspectPanel(view, "military", "battle:812", null, null, null, null, highCapacity: true);
            Assert(Enumerable.Range(4001, 35).All(id => bHi.Contains(id.ToString(), StringComparison.Ordinal)) &&
                   !bHi.Contains("(+5 more)", StringComparison.Ordinal),
                $"military battle:812 must show 35/35 under highCapacity:true:\n{bHi}");

            view.Military.AirportTileIndices = Enumerable.Range(15, 5).ToList();
            var port = new SettlementCompleteState { SettlementGuid = 341UL, Name = "AirCity", Status = "City" };
            port.AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "AirUnit_Fighter", Category = "Air",
                FailureFlags = "NoAirSpawnPointAvailable", FullFailureFlags = "NoAirSpawnPointAvailable"
            });
            port.AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Airfield", Category = "Air", IsAvailable = true, IsPositionable = true,
                ValidPlacementTilesTotalCount = 5,
                ValidPlacementTiles = Enumerable.Range(1, 5).Select(i => new DistrictPlacementOptionDto { TileIndex = 160 + i, Column = i, Row = 2 }).ToList()
            });
            view.Settlements.Add(port);
            string aHi = EnginePanelInspector.InspectPanel(view, "military", "air", null, null, null, null, highCapacity: true);
            Assert(Enumerable.Range(15, 5).All(i => aHi.Contains($"({i},0)", StringComparison.Ordinal)) &&
                   Enumerable.Range(1, 5).All(i => aHi.Contains($"({i},2)", StringComparison.Ordinal)) &&
                   !aHi.Contains("+2 more", StringComparison.Ordinal),
                $"military air must show 5/5 airfields & placements under highCapacity:true:\n{aHi}");
        });

        run("SR16-WC-4: Line caps, exact EOLs, zero BOM, lexical balance, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int MaxLines, bool RequireLf)[]
            {
                ("src/HumankindArena.CliHost/Panels/PanelInspectorCore.cs", 880, false),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs", 905, false),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.HighCap.cs", 250, true),
                ("src/HumankindArena.Orchestrator/Tests/SR16WondersCultureTests.cs", 1000, true)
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

    private static EmpireCompleteHumanView BuildBaseView(int turn, int frame, int seat, int w, int h, int era)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "sr16-r09",
                LoadId = "sr16-load",
                BridgeVersion = "0.6.20",
                Turn = turn,
                SandboxFrame = frame,
                EmpireIndex = seat,
                WorldWidth = w,
                WorldHeight = h
            },
            EraAndCulture = new EraAndCultureState { CurrentEraIndex = era },
            Map = new MapVisionState { TotalWorldTiles = w * h, HexTilesIncluded = true }
        };
    }

    private static string FindRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
        {
            if (File.Exists(Path.Combine(dir, "HumankindLLMArena.sln")))
                return dir;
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
        if (!condition) throw new InvalidOperationException("SR16-WC assertion failed: " + message);
    }
}
