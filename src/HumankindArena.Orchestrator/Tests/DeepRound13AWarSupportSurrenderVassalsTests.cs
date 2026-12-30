using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound13AWarSupportSurrenderVassalsTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static EmpireCompleteHumanView BuildBaseView(int viewer = 0, int turn = 356)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r13a",
                LoadId = "load-r13a",
                SandboxFrame = 5100,
                Turn = turn,
                WorldWidth = 60,
                WorldHeight = 40,
                WorldWrap = true,
                EmpireIndex = viewer,
                EmpireName = $"Empire{viewer}",
                NumberOfMajorEmpires = 5,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Turks", IsSelf = viewer == 0, IsAlive = true },
                    new() { EmpireIndex = 1, EmpireName = "Assyrians", IsSelf = viewer == 1, IsAlive = true },
                    new() { EmpireIndex = 2, EmpireName = "Brazilians", IsSelf = viewer == 2, IsAlive = true },
                    new() { EmpireIndex = 3, EmpireName = "Egyptians", IsSelf = viewer == 3, IsAlive = true }
                    // E4 intentionally UNMET
                }
            },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = viewer,
                NumberOfWars = 1
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                TotalWorldTiles = 60 * 40
            }
        };
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR13A-1: Your vs Opponent War Support labeling and AI-heuristic gloss on diplomacy and :morale (190 vs 0, 155 vs 35, unclamped Instant > 0, FoW partial gate)", () =>
        {
            // Live T356 E1 vs E3 shape: viewer Current=100, OverTime=+18 -> TurnsBeforeOutOfWarSupport=190;
            // opponent Current=0, OverTime=-2 -> TheirTurnsBeforeOutOfWarSupport=0.
            var view = BuildBaseView(viewer: 1, turn: 356);
            var rel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3,
                OtherEmpireName = "Egyptians",
                OtherFactionName = "Civilization_Era6_Egyptians",
                OtherEraIndex = 6,
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "War",
                IsAtWar = true,
                WarScoreStatus = "Direct",
                WarStartingTurn = 340,
                WarInitiatorEmpireIndex = 1,
                MyWarSupport = 100f,
                TheirWarSupport = 0f,
                TheirWarSupportKnown = true,
                WarSupportMaximum = 100f,
                WarSupportDeltaOverTime = 18f,
                WarSupportDeltaInstant = 0f,
                TurnsBeforeOutOfWarSupport = 190f,
                MyCurrentWarScoreExact = 50m,
                TheirCurrentWarScoreExact = 0m,
                TheirBaseWarSupportExact = 50m,
                TheirWarSupportMaximumExact = 100m,
                TheirWarSupportDeltaOverTimeExact = 0m,
                TheirWarSupportDeltaInstantExact = 0m,
                TheirTurnsBeforeOutOfWarSupport = 35f,
                Conflict = new EmbassyConflictDto
                {
                    ViewerEmpireIndex = 1,
                    PartnerEmpireIndex = 3,
                    RelationState = "War",
                    EffectiveState = "War",
                    CrisisStatus = "None"
                }
            };
            view.Diplomacy.MajorRelations.Add(rel);

            string detailLine = EnginePanelInspector.FormatWarSupportPanelDetail(rel);
            Assert(detailLine.Contains("- **Your War Support Detail**:", StringComparison.Ordinal) &&
                   detailLine.Contains("YourDeltaOverTime=`+18.0/t`", StringComparison.Ordinal) &&
                   detailLine.Contains("YourDeltaInstant=`0.0`", StringComparison.Ordinal) &&
                   detailLine.Contains("YourTurnsBeforeOutOfWarSupport=`190` (engine AI heuristic — not a countdown; over-time trend is >=0/t)", StringComparison.Ordinal) &&
                   detailLine.Contains("Opponent: Max=`100`, DeltaOverTime=`0/t`, DeltaInstant=`0`, TurnsBeforeOutOfWarSupport=`35` (engine AI heuristic — not a countdown; over-time trend is >=0/t)", StringComparison.Ordinal),
                $"Main diplomacy War Support Detail must label Your vs Opponent and gloss >=0/t AI heuristic:\n{detailLine}");

            string compactTag = EnginePanelInspector.FormatWarSupportCompactTag(rel);
            Assert(compactTag.Contains("YourWSTrend=`+18.0/t`", StringComparison.Ordinal) &&
                   compactTag.Contains("YourTurnsBeforeOutOfWarSupport=`190` (engine AI heuristic — not a countdown; over-time trend is >=0/t)", StringComparison.Ordinal) &&
                   compactTag.Contains("TheirTurnsBeforeOutOfWarSupport=`35` (engine AI heuristic — not a countdown; over-time trend is >=0/t)", StringComparison.Ordinal),
                $"Compact War Support tag must label Your vs Their sides and include AI-heuristic gloss:\n{compactTag}");

            // Unclamped case: DeltaOverTime < 0, DeltaInstant > 0, value > Max -> "(engine AI heuristic; unclamped)"
            var unclampedRel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "War",
                IsAtWar = true,
                WarScoreStatus = "Direct",
                WarSupportMaximum = 100f,
                WarSupportDeltaOverTime = -2f,
                WarSupportDeltaInstant = 40f,
                TurnsBeforeOutOfWarSupport = 115f,
                TheirWarSupportKnown = true,
                TheirWarSupportMaximumExact = 100m,
                TheirWarSupportDeltaOverTimeExact = -3m,
                TheirWarSupportDeltaInstantExact = -2m,
                TheirTurnsBeforeOutOfWarSupport = 8.5f
            };
            string unclampedLine = EnginePanelInspector.FormatWarSupportPanelDetail(unclampedRel);
            Assert(unclampedLine.Contains("YourTurnsBeforeOutOfWarSupport=`115` (engine AI heuristic; unclamped)", StringComparison.Ordinal) &&
                   unclampedLine.Contains("Opponent: Max=`100`, DeltaOverTime=`-3/t`, DeltaInstant=`-2`, TurnsBeforeOutOfWarSupport=`8.5` (engine indicator)", StringComparison.Ordinal),
                $"Unclamped Instant > 0 with turns > Max must gloss as unclamped while negative-trend opponent keeps engine indicator:\n{unclampedLine}");

            // :morale breakdown panel labels BOTH Your and Opponent sides cleanly + glosses >=0/t heuristic
            var moraleResp = new DiplomaticDetailResponse
            {
                SandboxFrame = 5101,
                MyMorale = new MoraleSideBreakdownDto
                {
                    EmpireIndex = 1,
                    OpponentEmpireIndex = 3,
                    MoraleExact = 100m,
                    MaxMoraleExact = 100m,
                    DefaultMoraleExact = 50m,
                    DeltaOverTimeTotalExact = 18m,
                    DeltaInstantTotalExact = 0m
                },
                TheirMorale = new MoraleSideBreakdownDto
                {
                    EmpireIndex = 3,
                    OpponentEmpireIndex = 1,
                    MoraleExact = 30m,
                    MaxMoraleExact = 100m,
                    DefaultMoraleExact = 50m,
                    DeltaOverTimeTotalExact = 0m,
                    DeltaInstantTotalExact = 0m
                }
            };
            string moralePanel = WarDiplomacyDetailPanels.FormatMoraleBreakdownPanel(view, rel, moraleResp);
            Assert(moralePanel.Contains("- Your Current War Support: `100/100`", StringComparison.Ordinal) &&
                   moralePanel.Contains("- Your Embassy Snapshot Parity:", StringComparison.Ordinal) &&
                   moralePanel.Contains("YourTurnsBeforeOutOfWarSupport=`190` (engine AI heuristic — not a countdown; over-time trend is >=0/t)", StringComparison.Ordinal) &&
                   moralePanel.Contains("- Your Per-Turn Delta Total: `+18`", StringComparison.Ordinal) &&
                   moralePanel.Contains("- Opponent Current War Support: `30/100`", StringComparison.Ordinal) &&
                   moralePanel.Contains("- Opponent Embassy Snapshot Parity: Base=`50`, Max=`100`, DeltaOverTime=`0/t`, DeltaInstant=`0`, TurnsBeforeOutOfWarSupport=`35` (engine AI heuristic — not a countdown; over-time trend is >=0/t)", StringComparison.Ordinal) &&
                   moralePanel.Contains("- Opponent Per-Turn Delta Total: `0`", StringComparison.Ordinal),
                $":morale panel must label both Your and Opponent sides and gloss >=0/t AI heuristic:\n{moralePanel}");

            // Partial contact FoW gate: Opponent parity must be suppressed on both main diplomacy and :morale
            rel.IsFullyKnown = false;
            string partialDetail = EnginePanelInspector.FormatWarSupportPanelDetail(rel);
            string partialMorale = WarDiplomacyDetailPanels.FormatMoraleBreakdownPanel(view, rel, moraleResp);
            Assert(!partialDetail.Contains("Opponent:", StringComparison.Ordinal) &&
                   !partialMorale.Contains("Opponent Embassy Snapshot Parity", StringComparison.Ordinal),
                $"Partial contact must hide opponent parity on main diplomacy and :morale:\n{partialDetail}\n---\n{partialMorale}");
        });

        runTest("DeepR13A-2: FoW-safe KnownOccupiedCityDto + view.Settlements occupied city identity and SurrenderReadout explored territory/city names", () =>
        {
            // DTO fail-closed defaults
            var emptyOc = new KnownOccupiedCityDto();
            Assert(emptyOc.Name == string.Empty &&
                   emptyOc.TerritoryIndex == -1 &&
                   emptyOc.OccupierEmpireIndex == null &&
                   emptyOc.SettlementGuid == null,
                "KnownOccupiedCityDto must default fail-closed (empty name, -1 territory, null occupier/guid).");
            var freshRel = new MajorDiplomaticRelationDto();
            Assert(freshRel.KnownPartnerOccupiedCities != null && freshRel.KnownPartnerOccupiedCities.Count == 0,
                "MajorDiplomaticRelationDto.KnownPartnerOccupiedCities must default to an empty list.");

            var view = BuildBaseView(viewer: 0, turn: 356);
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 12,
                Name = "Muscovy",
                SettlementName = "Moscow",
                OwnerEmpireIndex = 0,
                Claimed = true,
                IsOwnedByCity = true
            });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 19,
                Name = "Kansai",
                SettlementName = "Kyoto",
                OwnerEmpireIndex = 3,
                Claimed = true,
                IsOwnedByCity = true
            });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 24,
                Name = "Novgorod",
                SettlementName = "Novgorod",
                OwnerEmpireIndex = 2,
                Claimed = true,
                IsOwnedByCity = true
            });
            // Viewer-captured city from E2 (Moscow in Terr#12)
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 7001UL,
                Name = "Moscow",
                Status = "City",
                CityFlags = "Captured",
                OriginalEmpireIndex = 2,
                MainTerritoryIndex = 12
            });

            var rel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherEmpireName = "Brazilians",
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "War",
                IsAtWar = true,
                WarScoreStatus = "Direct",
                KnownPartnerCityTerritoryCount = 4,
                KnownPartnerOccupiedCityTerritoryCount = 2,
                KnownPartnerOccupiedCities = new List<KnownOccupiedCityDto>
                {
                    // Duplicate of viewer-captured Moscow -> must deduplicate cleanly!
                    new() { Name = "Moscow", TerritoryIndex = 12, OccupierEmpireIndex = 0, SettlementGuid = 7001UL },
                    // Explored + known E3 occupier -> must render!
                    new() { Name = "Kyoto", TerritoryIndex = 19, OccupierEmpireIndex = 3, SettlementGuid = 7002UL },
                    // Unexplored Terr#99 held by known E3 -> FoW must filter out!
                    new() { Name = "SecretFogCity", TerritoryIndex = 99, OccupierEmpireIndex = 3, SettlementGuid = 7003UL },
                    // Explored Terr#24 held by UNMET E4 -> FoW must filter out!
                    new() { Name = "UnmetHeldCity", TerritoryIndex = 24, OccupierEmpireIndex = 4, SettlementGuid = 7004UL }
                }
            };
            view.Diplomacy.MajorRelations.Add(rel);

            string preWar = EnginePanelInspector.FormatPreWarImpactLine(view, rel);
            Assert(preWar.Contains("KnownOccupiedCityTerrs=`2`", StringComparison.Ordinal) &&
                   preWar.Contains("OccupiedByOthers=[Moscow (Terr#12, held by YOU), Kyoto (Terr#19, held by E3)]", StringComparison.Ordinal) &&
                   !preWar.Contains("SecretFogCity", StringComparison.Ordinal) &&
                   !preWar.Contains("Terr#99", StringComparison.Ordinal) &&
                   !preWar.Contains("UnmetHeldCity", StringComparison.Ordinal) &&
                   !preWar.Contains("E4", StringComparison.Ordinal),
                $"Occupied city identity must combine & deduplicate viewer-captured + FoW-safe KnownPartnerOccupiedCities and block fog/unmet leaks:\n{preWar}");

            // SurrenderReadout enriches explored territory/city names and hides unexplored territories.
            view.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto
            {
                PoolAllocationIndex = 1,
                WinnerEmpireIndex = 0,
                LoserEmpireIndex = 2,
                EmpireToFill = 0,
                Status = "Draft",
                EditorSlot = "ForcedOtherToSurrenderProposition",
                ReceivesEdits = true,
                WinnerWarScoreExact = 100m,
                OverallDemandCostExact = 0m,
                IncludedTerritoriesCostExact = 25m,
                TerritoryTerms = new List<SurrenderTerritoryTermDto>
                {
                    new() { TerritoryIndex = 12, Connectivity = "Direct", WarCostExact = 25m, Included = true, FailureFlags = "None" },
                    new() { TerritoryIndex = 24, Connectivity = "Direct", WarCostExact = 25m, Included = false, FailureFlags = "None" },
                    new() { TerritoryIndex = 99, Connectivity = "Direct", WarCostExact = 25m, Included = false, FailureFlags = "None" }
                }
            });
            string dipPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            Assert(dipPanel.Contains("Terr#12 Muscovy [City: Moscow] (Direct, cost 25)", StringComparison.Ordinal) &&
                   dipPanel.Contains("Terr#24 Novgorod (Direct, cost 25)", StringComparison.Ordinal) &&
                   !dipPanel.Contains("Terr#99", StringComparison.Ordinal),
                $"SurrenderReadout must enrich explored territory/city names without duplicating identical names or leaking unexplored Terr#99:\n{dipPanel}");
        });

        runTest("DeepR13A-3: Pending SubmissionCost guidance fires on active direct war when null without leaking unexplored tiles, and yields to exact quote when draft opens", () =>
        {
            var view = BuildBaseView(viewer: 0, turn: 356);
            var warRel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherEmpireName = "Brazilians",
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "War",
                IsAtWar = true,
                WarScoreStatus = "Direct",
                KnownPartnerCityTerritoryCount = 3,
                SubmissionCostExact = null
            };
            view.Diplomacy.MajorRelations.Add(warRel);

            string pendingLine = EnginePanelInspector.FormatPreWarImpactLine(view, warRel);
            Assert(pendingLine.Contains("SubmissionCost=unavailable until draft opens (call surrender_terms(empireId=2, op=\"force\", submit=false) for exact engine quote; formula in rules/diplomacy)", StringComparison.Ordinal),
                $"Active direct war with KnownCityTerrs>0 and null SubmissionCostExact must show pending-draft guidance:\n{pendingLine}");

            // Force Surrender Ready with null KnownPartnerCityTerritoryCount also triggers guidance
            warRel.KnownPartnerCityTerritoryCount = null;
            warRel.AvailableActions.Add(new DiplomaticActionOptionDto
            {
                Action = "AllowToForceOtherToSurrender",
                IsAvailable = true,
                CanAfford = true,
                FailureFlags = "None"
            });
            string readyLine = EnginePanelInspector.FormatPreWarImpactLine(view, warRel);
            Assert(readyLine.Contains("SubmissionCost=unavailable until draft opens (call surrender_terms(empireId=2, op=\"force\", submit=false)", StringComparison.Ordinal),
                $"Force Surrender Ready with null SubmissionCostExact must show pending-draft guidance:\n{readyLine}");

            // Once draft opens and SubmissionCostExact is populated, exact quote renders instead of pending note
            warRel.SubmissionCostExact = 112.5m;
            string exactLine = EnginePanelInspector.FormatPreWarImpactLine(view, warRel);
            Assert(exactLine.Contains("SubmissionCost=`112.5`", StringComparison.Ordinal) &&
                   !exactLine.Contains("unavailable until draft opens", StringComparison.Ordinal),
                $"Populated SubmissionCostExact must render exact quote without pending notice:\n{exactLine}");

            // Linked vassal war or Peace must NEVER prompt direct surrender_terms(op="force")
            warRel.SubmissionCostExact = null;
            warRel.KnownPartnerCityTerritoryCount = 3;
            warRel.WarScoreStatus = "Linked";
            warRel.DiplomaticState = "VassalToExternal";
            string linkedLine = EnginePanelInspector.FormatPreWarImpactLine(view, warRel);
            Assert(!linkedLine.Contains("unavailable until draft opens", StringComparison.Ordinal),
                $"Linked vassal war must not suggest direct surrender_terms(op=\"force\"):\n{linkedLine}");

            warRel.WarScoreStatus = "None";
            warRel.DiplomaticState = "Peace";
            warRel.IsAtWar = false;
            string peaceLine = EnginePanelInspector.FormatPreWarImpactLine(view, warRel);
            Assert(!peaceLine.Contains("unavailable until draft opens", StringComparison.Ordinal),
                $"Peace relation must not emit wartime SubmissionCost pending-draft prompt:\n{peaceLine}");
        });

        runTest("DeepR13A-4: Global Known Vassalage summary & rival [Vassal of E#]/[Liege of E#] tags work when viewer is sovereign and respect FoW/alive gates", () =>
        {
            var view = BuildBaseView(viewer: 0, turn: 356);
            view.Diplomacy.LiegeEmpireIndex = -1;
            view.Diplomacy.VassalEmpireIndices = new List<int>();
            view.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 1,
                    OtherEmpireName = "Assyrians",
                    OtherFactionName = "Civilization_Era6_Assyrians",
                    OtherIsAlive = true,
                    IsFullyKnown = true,
                    DiplomaticState = "Peace",
                    IsAtWar = false,
                    Conflict = new EmbassyConflictDto
                    {
                        ViewerEmpireIndex = 0,
                        PartnerEmpireIndex = 1,
                        RelationState = "Peace",
                        EffectiveState = "Peace",
                        KnownPartnerVassals = new List<int> { 2, 4 } // E4 is UNMET (not in MajorRelations) -> must be hidden!
                    }
                },
                new()
                {
                    OtherEmpireIndex = 2,
                    OtherEmpireName = "Brazilians",
                    OtherFactionName = "Civilization_Era6_Brazilians",
                    OtherIsAlive = true,
                    IsFullyKnown = true,
                    DiplomaticState = "VassalToExternal",
                    IsAtWar = false,
                    Conflict = new EmbassyConflictDto
                    {
                        ViewerEmpireIndex = 0,
                        PartnerEmpireIndex = 2,
                        RelationState = "VassalToExternal",
                        EffectiveState = "Peace",
                        KnownPartnerLiege = 1
                    }
                },
                new()
                {
                    OtherEmpireIndex = 3,
                    OtherEmpireName = "Egyptians",
                    OtherFactionName = "Civilization_Era6_Egyptians",
                    OtherIsAlive = true,
                    IsFullyKnown = false, // Partial contact -> must NOT disclose vassal links!
                    DiplomaticState = "PartialyKnown",
                    IsAtWar = false,
                    Conflict = new EmbassyConflictDto
                    {
                        ViewerEmpireIndex = 0,
                        PartnerEmpireIndex = 3,
                        RelationState = "PartialyKnown",
                        EffectiveState = "PartialyKnown",
                        KnownPartnerLiege = 1
                    }
                }
            };

            string statusLine = EnginePanelInspector.FormatLiegeVassalStatusLine(view.Diplomacy);
            Assert(statusLine.Contains("Known Vassalage", StringComparison.Ordinal) &&
                   statusLine.Contains("E2 (Brazilians) is Vassal of E1 (Assyrians)", StringComparison.Ordinal) &&
                   !statusLine.Contains("E4", StringComparison.Ordinal) &&
                   !statusLine.Contains("E3", StringComparison.Ordinal),
                $"Sovereign viewer must still see known full-contact third-party vassalage without leaking unmet E4 or partial E3:\n{statusLine}");

            string e1Tag = EnginePanelInspector.FormatLiegeVassalRelationTag(view.Diplomacy, 1);
            string e2Tag = EnginePanelInspector.FormatLiegeVassalRelationTag(view.Diplomacy, 2);
            string e3Tag = EnginePanelInspector.FormatLiegeVassalRelationTag(view.Diplomacy, 3);
            Assert(e1Tag.Contains("[Liege of E2]", StringComparison.Ordinal) &&
                   !e1Tag.Contains("E4", StringComparison.Ordinal) &&
                   e2Tag.Contains("[Vassal of E1]", StringComparison.Ordinal) &&
                   e3Tag.Length == 0,
                $"Rival header tags mismatch: E1='{e1Tag}', E2='{e2Tag}', E3='{e3Tag}'");

            // Viewer's own liege/vassal tags take precedence and coexist with global known vassalage summary
            view.Diplomacy.VassalEmpireIndices = new List<int> { 3 };
            Assert(EnginePanelInspector.FormatLiegeVassalRelationTag(view.Diplomacy, 3).Contains("[YOUR VASSAL]", StringComparison.Ordinal),
                "Own vassal must keep [YOUR VASSAL] tag.");
            string combinedStatus = EnginePanelInspector.FormatLiegeVassalStatusLine(view.Diplomacy);
            Assert(combinedStatus.Contains("Liege / Vassal Status", StringComparison.Ordinal) &&
                   combinedStatus.Contains("Your vassals", StringComparison.Ordinal) &&
                   combinedStatus.Contains("E2 (Brazilians) is Vassal of E1 (Assyrians)", StringComparison.Ordinal),
                $"Own liege/vassal status must coexist with third-party Known Vassalage:\n{combinedStatus}");
        });

        runTest("DeepR13A-5: WarScore vs WarSupport 1-line mechanics note on :war_score preserves Total War Score and DeepRound08D invariants", () =>
        {
            var view = BuildBaseView(viewer: 1, turn: 356);
            var warRel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "War",
                IsAtWar = true,
                WarScoreStatus = "Direct"
            };
            view.Diplomacy.MajorRelations.Add(warRel);

            var detail = new DiplomaticDetailResponse
            {
                SandboxFrame = 5102,
                MyWarScore = new WarScoreSideBreakdownDto
                {
                    EmpireIndex = 1,
                    OpponentEmpireIndex = 2,
                    TotalWarScoreExact = 25m,
                    FromCapturedCitiesExact = 25m,
                    CapturedCityTerritoriesCount = 1,
                    WarScoreGlobalMultiplierExact = 1m
                },
                TheirWarScore = new WarScoreSideBreakdownDto
                {
                    EmpireIndex = 2,
                    OpponentEmpireIndex = 1,
                    TotalWarScoreExact = 0m,
                    WarScoreGlobalMultiplierExact = 1m
                }
            };

            string panel = WarDiplomacyDetailPanels.FormatWarScoreBreakdownPanel(view, warRel, detail);
            Assert(panel.Contains("- Total War Score: `25`", StringComparison.Ordinal) &&
                   panel.Contains("- Total War Score: `0`", StringComparison.Ordinal) &&
                   panel.Contains("*War Score rule*:", StringComparison.Ordinal) &&
                   panel.Contains("shift War Support (not War Score)", StringComparison.Ordinal) &&
                   panel.Contains("Captured Enemy City Territories, Ongoing Demands, and Previous White Peace × WarScoreGlobalMultiplier", StringComparison.Ordinal) &&
                   !panel.Contains("battles", StringComparison.OrdinalIgnoreCase) &&
                   !panel.Contains("occupied outposts", StringComparison.OrdinalIgnoreCase),
                $"WarScore panel rule note or DeepR8D safety mismatch:\n{panel}");

            // Null WarScoreGlobalMultiplier still omits "- War Score Global Multiplier"
            string nullPanel = WarDiplomacyDetailPanels.FormatWarScoreBreakdownPanel(view, warRel, new DiplomaticDetailResponse
            {
                SandboxFrame = 5103,
                MyWarScore = new WarScoreSideBreakdownDto { TotalWarScoreExact = null, WarScoreGlobalMultiplierExact = null },
                TheirWarScore = new WarScoreSideBreakdownDto { TotalWarScoreExact = 0m, WarScoreGlobalMultiplierExact = null }
            });
            Assert(nullPanel.Contains("- Total War Score: `unknown`", StringComparison.Ordinal) &&
                   !nullPanel.Contains("War Score Global Multiplier", StringComparison.Ordinal),
                $"Null multiplier must stay omitted:\n{nullPanel}");
        });

        runTest("DeepR13A-6: Source hygiene, FoW gates, zero LocalEmpire/EffectMapper, and strict <=980 line caps", () =>
        {
            string root = FindRepoRoot();
            string bridgeFacts = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyActionCostFacts.cs"));
            Assert(bridgeFacts.Contains("KnownPartnerOccupiedCities", StringComparison.Ordinal) &&
                   bridgeFacts.Contains("IsPositionVisibleFor(si.TileIndex, viewer)", StringComparison.Ordinal) &&
                   bridgeFacts.Contains("DiplomaticViewerRules.KnowsMajor(view.Meta, si.EmpireIndex)", StringComparison.Ordinal) &&
                   !bridgeFacts.Contains("LocalEmpire", StringComparison.Ordinal) &&
                   !bridgeFacts.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !bridgeFacts.Contains("GetSubmissionWarCost(", StringComparison.Ordinal),
                "DiplomacyActionCostFacts.cs must enforce FoW gate on KnownPartnerOccupiedCities, avoid out-of-band GetSubmissionWarCost, and contain zero LocalEmpire/EffectMapper.");

            string[] ownedFiles =
            {
                "src/HumankindArena.Contracts/DiplomacyGraphAndActionModels.cs",
                "src/HumankindLLMBridge/Extractors/DiplomacyActionCostFacts.cs",
                "src/HumankindArena.CliHost/Panels/WarAndVassalPanels.cs",
                "src/HumankindArena.CliHost/Panels/WarDiplomacyDetailPanels.cs",
                "src/HumankindArena.CliHost/Panels/SurrenderReadout.cs",
                "src/HumankindArena.Orchestrator/Tests/DeepRound13AWarSupportSurrenderVassalsTests.cs"
            };
            foreach (string relPath in ownedFiles)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Round 13A owned file missing: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= 980,
                    $"Round 13A owned file {relPath} has {lines.Length} lines (strict limit <= 980).");
                if (!relPath.EndsWith("Tests.cs", StringComparison.Ordinal))
                {
                    string src = string.Join("\n", lines);
                    Assert(!src.Contains("LocalEmpire", StringComparison.Ordinal) &&
                           !src.Contains("EffectMapper", StringComparison.Ordinal),
                        $"Round 13A production file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }
        });
    }
}
