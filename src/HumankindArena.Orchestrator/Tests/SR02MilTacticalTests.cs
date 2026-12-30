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

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-02 Military, Tactical Combat, BF[0], ManualBattleWindow, Validator Unthrottling &amp; HighCapacity Scaling tests.
/// </summary>
public static class SR02MilTacticalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR02-1 (BF[0]): PathFailureDetail, BattleApproachFeedback, RansackSelection, and CursorUnavailable surface FoW-safe blockers and tips", () =>
        {
            var view = BuildBaseView(seat: 3, turn: 94, frame: 200, width: 20, height: 10);
            view.Map.HexTilesIncluded = true;
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 2, Column = 2, Row = 0, VisibilityState = "LiveVisible"
            });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 3, Column = 3, Row = 0, VisibilityState = "ExploredFogged",
                DistrictName = "Extension_Fort", NodeFlags = "CannotClimbFortification|PrivateRoad"
            });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 4, Column = 4, Row = 0, VisibilityState = "LiveVisible",
                DistrictName = "Extension_Fort", NodeFlags = "ClimbWall|CannotClimbFortification|CannotCrossHostileFortifications"
            });
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 1101UL, OwnerEmpireIndex = 3, TileIndex = 2, Column = 2, Row = 0,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL, MovementRatio = 1f, MovementRatioExact = 1m } }
            });
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 2202UL, OwnerEmpireIndex = 1, TileIndex = 4, Column = 4, Row = 0
            });

            // (a) Fogged tile: emits OutsideLiveSight and NEVER leaks DistrictName or NodeFlags.
            var fogCmd = new GameActionCommandDto
            {
                ActionId = "sr02-fog", ActionType = "move_army",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "1101", ["tileIndex"] = "3", ["maxTurns"] = "1" }
            };
            var fogRes = new GameActionResultDto
            {
                ActionId = "sr02-fog", ActionType = "move_army", Succeeded = false, IsTimeout = false,
                OutcomeKind = OrderOutcomeKind.Failed, OrderResponse = "PlayerPathUnavailable", PathResultStatus = null
            };
            string fogDetail = SimulationOrderToolHandler.PathFailureDetail(fogCmd, fogRes, view);
            Assert(fogDetail.Contains("OutsideLiveSight", StringComparison.Ordinal) &&
                   fogDetail.Contains("(3,0) outside live sight", StringComparison.Ordinal) &&
                   !fogDetail.Contains("FortifiedDistrict", StringComparison.Ordinal) &&
                   !fogDetail.Contains("CannotClimbFortification", StringComparison.Ordinal) &&
                   !fogDetail.Contains("PrivateRoad", StringComparison.Ordinal),
                $"Fogged PathFailureDetail must emit OutsideLiveSight without leaking hidden blockers:\n{fogDetail}");

            // (b) LiveVisible hex: reports visible district name and verified NodeFlags without inventing FortifiedDistrict.
            var fortCmd = new GameActionCommandDto
            {
                ActionId = "sr02-fort", ActionType = "move_army",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "1101", ["tileIndex"] = "4", ["maxTurns"] = "2" }
            };
            var fortRes = new GameActionResultDto
            {
                ActionId = "sr02-fort", ActionType = "move_army", Succeeded = false, IsTimeout = false,
                OutcomeKind = OrderOutcomeKind.Failed, OrderResponse = "PlayerPathUnavailable", PathResultStatus = "Fail"
            };
            string fortDetail = SimulationOrderToolHandler.PathFailureDetail(fortCmd, fortRes, view);
            Assert(!fortDetail.Contains("FortifiedDistrict", StringComparison.Ordinal) &&
                   fortDetail.Contains("visible district: Extension_Fort", StringComparison.Ordinal) &&
                   fortDetail.Contains("ClimbWall", StringComparison.Ordinal) &&
                   fortDetail.Contains("CannotClimbFortification", StringComparison.Ordinal) &&
                   fortDetail.Contains("CannotCrossHostileFortifications", StringComparison.Ordinal) &&
                   fortDetail.Contains("unconfirmed", StringComparison.Ordinal),
                $"LiveVisible fortified PathFailureDetail must surface verified district/flags without inventing FortifiedDistrict:\n{fortDetail}");

            // (c) BattleApproachFeedback.Failure surfaces visible fortification flags for both MainBorough and Army on LiveVisible hex.
            var distReq = new BattlePreviewRequestDto
            {
                ArmyGuid = 1101UL, TargetDistrictGuid = 500UL,
                ExpectedGameId = view.Meta.GameId, ExpectedLoadId = view.Meta.LoadId, ExpectedTurn = view.Meta.Turn,
                Approach = new RouteOptions { MaxTurns = 2 }
            };
            var distDto = new BattlePreviewDto
            {
                ViewerEmpireIndex = 3, AttackerEmpireIndex = 3, AttackerArmyGuid = 1101UL, AttackerTileIndex = 2,
                DefenderGuid = 500UL, DefenderKind = "MainBorough", DefenderEmpireIndex = 1,
                BattleTileIndex = 4, BattleColumn = 4, BattleRow = 0,
                GameId = view.Meta.GameId, LoadId = view.Meta.LoadId, Turn = view.Meta.Turn,
                Succeeded = false, IsValid = false, EngineValid = null, IsFinished = null,
                RequestStatus = "Completed", UnavailableReason = "ApproachFail", PathResultStatus = "Fail",
                ApproachStatus = FieldApproachStatus.NoPath,
                EffectiveApproach = new RouteOptions { MaxTurns = 2, AcceptHostileAtDestination = true }
            };
            string? distFb = BattleApproachFeedback.Failure(view, distReq, distDto);
            Assert(distFb != null && !distFb.Contains("FortifiedDistrict", StringComparison.Ordinal) &&
                   distFb.Contains("visible district: Extension_Fort", StringComparison.Ordinal) &&
                   distFb.Contains("CannotClimbFortification", StringComparison.Ordinal) &&
                   distFb.Contains("unconfirmed", StringComparison.Ordinal),
                $"BattleApproachFeedback must surface verified district/flags neutrally for MainBorough:\n{distFb}");

            // (d) RansackSelection + CursorUnavailable disambiguate ransack_trade vs current-tile ransack.
            string? ransackErr = SimulationOrderToolHandler.ValidateRansackTilePreflight(view, new Dictionary<string, string>
            {
                ["armyGuid"] = "1101", ["tileIndex"] = "4", ["stop"] = "false"
            });
            Assert(ransackErr != null &&
                   ransackErr.Contains("ERROR [RansackSelection]", StringComparison.Ordinal) &&
                   ransackErr.Contains("ransack_trade:<tile|x,y>", StringComparison.Ordinal) &&
                   ransackErr.Contains("current tile", StringComparison.Ordinal),
                $"RansackSelection must disambiguate ransack_trade vs current tile:\n{ransackErr}");

            string root = FindRepoRoot();
            const string tools = "src/HumankindArena.Orchestrator/Tools/";
            string entry = ReadRepo(root, tools + "InspectionAndMetaToolHandler.Map.cs");
            string handlerSrc = ReadRepo(root, tools + "ArmyCursorFeedback.cs");
            Assert(entry.Contains("ArmyCursorFailureHint(view,q,current,moveObservation,moveCaptured,rosterReview)", StringComparison.Ordinal) &&
                   handlerSrc.Contains("partial class InspectionAndMetaToolHandler", StringComparison.Ordinal) &&
                   handlerSrc.Contains("private static string ArmyCursorFailureHint(", StringComparison.Ordinal),
                "CursorUnavailable must call the reviewed hint in the same handler.");
            Assert(handlerSrc.Contains("q.Cursor==\"Ransack\"", StringComparison.Ordinal) &&
                   handlerSrc.Contains("ransack_trade:<tile|x,y>", StringComparison.Ordinal) &&
                   handlerSrc.Contains("army_upkeep(op=\\\"ransack\\\"", StringComparison.Ordinal),
                "InspectionAndMetaToolHandler CursorUnavailable path must explain ransack_trade vs current-tile ransack.");
        });

        run("SR02-2 (SR01-P0-1): ManualBattleWindow detects Confirmation needing human even when ForceAIControl=true without breaking Published/Current/LiveActionable", () =>
        {
            var b = new BattleCompleteState
            {
                BattleGuid = 5580UL, BattleState = BattlePhase.StateConfirmation, IsFinished = false,
                AttackerEmpireIndex = 0, DefenderEmpireIndex = 2, AttackerConfirmationReady = false,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0, BattleState = BattlePhase.StateConfirmation, ViewerRole = "Attacker",
                    OwnGroupRole = "Attacker", OwnContenderVerified = true, PlayerControlEnabled = true,
                    RequireManualBattles = true, ForceAIControl = true, OwnConfirmationReady = false,
                    CanConfirmNow = true, CanRequestInstantResolveNow = true, CanRetreatNow = true
                }
            };
            Assert(ManualBattleWindow.ConfirmationRequiresHuman(b, 0),
                "ConfirmationRequiresHuman must return true when unconfirmed in Confirmation even with ForceAIControl=true.");
            Assert(ManualBattleWindow.ConfirmationNeedsHumanEvenWithAi(BattlePhase.StateConfirmation, false, 0, 0, false, true, true),
                "ConfirmationNeedsHumanEvenWithAi must return true for unconfirmed Confirmation with forceAI=true.");
            Assert(!ManualBattleWindow.ConfirmationNeedsHumanEvenWithAi(BattlePhase.StateContenderRound, false, 0, 0, false, true, true),
                "ConfirmationNeedsHumanEvenWithAi must stay false outside Confirmation.");
            Assert(!ManualBattleWindow.ConfirmationNeedsHumanEvenWithAi(BattlePhase.StateConfirmation, false, 0, 0, true, true, true),
                "ConfirmationNeedsHumanEvenWithAi must return false once confirmed.");
            Assert(!ManualBattleWindow.LiveActionable(0, 5580UL, BattlePhase.StateConfirmation, false, 0, true, false, null, false, null, true),
                "LiveActionable must preserve legacy forceAI==false contract.");

            b.AttackerConfirmationReady = true;
            b.ViewerTurn.OwnConfirmationReady = true;
            Assert(!ManualBattleWindow.ConfirmationRequiresHuman(b, 0),
                "ConfirmationRequiresHuman must return false once OwnConfirmationReady=true.");
        });

        run("SR02-3 ([A] truncations): MilitaryAndSocietyValidator and MilitaryDiffVerifier remove fixed .Take(3/4/5/8) caps", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 150, frame: 300, width: 20, height: 10);
            view.Meta.BridgeVersion = "0.6.15";
            view.EraAndCulture.AffinityOrientation = "Aesthete";
            for (int i = 1; i <= 10; i++)
                view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = i, OwnerEmpireIndex = 0, Name = $"Terr{i}" });
            string bombErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string> { ["ability"] = "aesthete_culture_bomb" }
            }, view) ?? string.Empty;
            Assert(bombErr.Contains("territoryId=\"10\"", StringComparison.Ordinal),
                $"aesthete_culture_bomb preflight must list all 10 own territories without .Take(8):\n{bombErr}");

            view.EraAndCulture.AffinityOrientation = "Expansionist";
            for (int i = 0; i < 7; i++)
                view.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 4000UL + (ulong)i, OwnerEmpireIndex = 0, Column = i, Row = 1, TileIndex = 20 + i, IsLocked = false,
                    AvailableUnitTags = new List<string>(),
                    Units = Enumerable.Range(0, 5).Select(u => new UnitCompleteState { UnitGuid = (ulong)(i * 10 + u + 1), DefinitionName = $"Unit_Type_{u}" }).ToList()
                });
            string annexErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string> { ["ability"] = "expansionist_annex" }
            }, view) ?? string.Empty;
            Assert(annexErr.Contains("armyId=\"4006\"", StringComparison.Ordinal),
                $"expansionist_annex preflight must list all 7 unlocked own armies without .Take(5):\n{annexErr}");

            string settlerErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "use_settler_ability",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "4000" }
            }, view) ?? string.Empty;
            Assert(settlerErr.Contains("Unit_Type_4", StringComparison.Ordinal),
                $"use_settler_ability preflight must list all 5 distinct unit defs without .Take(4):\n{settlerErr}");

            // Merge neighbor check: 5 open same-domain adjacent hexes on row 5 (clear of armies at 20..26; no .Take(3)).
            var centerHex = new HexTileCompleteState { TileIndex = 105, Column = 5, Row = 5, IsWater = false, Neighbors = new List<HexNeighborEdgeDto>() };
            view.Map.ExploredHexTiles.Add(centerHex);
            int[] neighborTiles = { 104, 106, 85, 86, 125 };
            foreach (int nt in neighborTiles)
            {
                centerHex.Neighbors.Add(new HexNeighborEdgeDto { TileIndex = nt, Column = nt % 20, Row = nt / 20 });
                view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = nt, Column = nt % 20, Row = nt / 20, IsWater = false, NodeFlags = "Stoppable" });
            }
            view.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 9001UL, OwnerEmpireIndex = 0, Column = 4, Row = 5, TileIndex = 104, Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL, MovementRatio = 1f } } });
            view.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 9002UL, OwnerEmpireIndex = 0, Column = 5, Row = 5, TileIndex = 105, IsOnWater = false, Units = new List<UnitCompleteState> { new() { UnitGuid = 2UL, MovementRatio = 1f } } });
            string mergeErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionType = "move_army",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "9001", ["tileIndex"] = "105" }
            }, view) ?? string.Empty;
            Assert(mergeErr.Contains("`(6,5)`", StringComparison.Ordinal) &&
                   mergeErr.Contains("`(5,4)`", StringComparison.Ordinal) &&
                   mergeErr.Contains("`(6,4)`", StringComparison.Ordinal) &&
                   mergeErr.Contains("`(5,6)`", StringComparison.Ordinal),
                $"move_army own-occupation hint must show all open adjacent merge hexes without .Take(3):\n{mergeErr}");

            string root = FindRepoRoot();
            string diffSrc = ReadRepo(root, "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/MilitaryDiffVerifier.cs");
            Assert(!diffSrc.Contains(".Take(3)", StringComparison.Ordinal),
                "MilitaryDiffVerifier.cs must not truncate adjacent foreign armies with .Take(3).");
        });

        run("SR02-4: AirProduction collapseCompleted and LateWarTelemetryPanels.Compact compaction thresholds scale cleanly in HighCapacity", () =>
        {
            var hi = PromptBudgetPolicy.HighCapacity1M70;
            var legacy = PromptBudgetPolicy.Legacy80K;

            // (a) AirProduction: 4 completed air techs collapse in Legacy80K, expand in HighCapacity1M70.
            var airView = BuildBaseView(seat: 0, turn: 420, frame: 500, width: 20, height: 10);
            for (int i = 1; i <= 4; i++)
            {
                airView.Technology.AllTechnologies.Add(new TechnologyNodeDto
                {
                    DefinitionName = $"Tech_Air_{i}", LocalizedName = $"AirTech{i}", EraIndex = 5,
                    State = "Completed", UnlockedConstructibles = new List<string> { "AirUnit_Fighter" }
                });
            }
            string airLegacy = EnginePanelInspector.RenderAirSiteSummaryAndProductionForPolicy(airView, legacy);
            string airHi = EnginePanelInspector.RenderAirSiteSummaryAndProductionForPolicy(airView, hi);
            Assert(airLegacy.Contains("- Completed (4):", StringComparison.Ordinal) &&
                   !airHi.Contains("- Completed (4):", StringComparison.Ordinal) &&
                   airHi.Contains("- Tech_Air_4 AirTech4 | Completed", StringComparison.Ordinal),
                $"AirProduction completed-tech collapse mismatch:\n[legacy] {airLegacy}\n[hi] {airHi}");

            // (b) LateWarTelemetryPanels.Compact: statuses (>=4), stealth (>3), surveillance (>3), foreign districts (>=6).
            var lateView = BuildBaseView(seat: 0, turn: 420, frame: 500, width: 20, height: 10);
            var lateDto = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 420, SandboxFrame = 500,
                OwnArmyStatuses = new List<EntityActiveStatusesDto>(),
                OwnArmyStealthDetails = new List<ArmyStealthDetailDto>(),
                OwnSettlementSurveillance = new List<SettlementSurveillanceDto>(),
                DistrictCombatDetails = new List<DistrictCombatDetailDto>()
            };
            for (int i = 1; i <= 5; i++)
            {
                lateDto.OwnArmyStatuses.Add(new EntityActiveStatusesDto
                {
                    EntityGuid = 800UL + (ulong)i, EntityKind = "Army",
                    Statuses = new List<ActiveStatusDto>
                    {
                        new() { DefinitionName = "Status_Supply", LocalizedName = "Supplied", RemainingTurns = 3, InitialDuration = 5, State = "Running", TurnWhenApplied = 418 }
                    }
                });
                lateDto.OwnArmyStealthDetails.Add(new ArmyStealthDetailDto
                {
                    ArmyGuid = 900UL + (ulong)i, UncoveredCauseFlags = "None", IsWatchingCity = false, IsDecoy = false, IsTrespassingFatal = false, IsSpyHuntedFatal = false
                });
                lateDto.OwnSettlementSurveillance.Add(new SettlementSurveillanceDto
                {
                    SettlementGuid = 1000UL + (ulong)i, IsManipulated = false, CrisisActive = false
                });
            }
            lateView.Map.HexTilesIncluded = true;
            lateView.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 2, Claimed = true, OwnerEmpireIndex = 1, SettlementGuid = 9001UL
            });
            for (int i = 0; i < 6; i++)
            {
                int tile = 60 + i;
                ulong dg = 7000UL + (ulong)i;
                lateView.Map.ExploredHexTiles.Add(new HexTileCompleteState
                {
                    TileIndex = tile, Column = tile % 20, Row = tile / 20,
                    TerritoryIndex = 2, VisibilityState = "LiveVisible", VisibleDistrictGuid = dg, DistrictName = "Extension_Fort"
                });
                lateDto.DistrictCombatDetails.Add(new DistrictCombatDetailDto
                {
                    SettlementGuid = null, DistrictGuid = dg, TileIndex = tile, IsOwnedByViewer = false,
                    FortificationBonusDisplay = "20", FortificationBonusDisplaySource = "FixedPointExtension.Format"
                });
            }
            lateView.LateWarTelemetry = lateDto;

            var sbLeg = new StringBuilder();
            var sbHi = new StringBuilder();
            LateWarTelemetryPanels.AppendCompactLateWarDetails(sbLeg, lateView, lateDto, legacy);
            LateWarTelemetryPanels.AppendCompactLateWarDetails(sbHi, lateView, lateDto, hi);
            string leg = sbLeg.ToString();
            string hiText = sbHi.ToString();
            Assert(leg.Contains("Army Stealth (Baseline)", StringComparison.Ordinal) &&
                   leg.Contains("Settlement Surveillance (Quiet)", StringComparison.Ordinal) &&
                   leg.Contains("Foreign fortified/special districts (6", StringComparison.Ordinal),
                $"Legacy compact thresholds must still summarize:\n{leg}");
            Assert(!hiText.Contains("Army Stealth (Baseline)", StringComparison.Ordinal) &&
                   !hiText.Contains("Settlement Surveillance (Quiet)", StringComparison.Ordinal) &&
                   !hiText.Contains("Foreign fortified/special districts (6", StringComparison.Ordinal) &&
                   hiText.Contains("armyId=905", StringComparison.Ordinal) &&
                   hiText.Contains("settlementId=1005", StringComparison.Ordinal) &&
                   (hiText.Contains("Entity `805`", StringComparison.Ordinal) || hiText.Contains("Army `805`", StringComparison.Ordinal)),
                $"HighCapacity compact late-war must expand statuses/stealth/surveillance/foreign districts:\n{hiText}");
        });

        run("SR02-5: Modified and created files obey line caps, EOL invariants, zero BOM, balanced braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int MaxLines, bool ExpectCrlf)[]
            {
                ("src/PlayerScope/BridgeGuard/ManualBattleWindow.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/PathFailureDetail.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/Tools/BattleApproachFeedback.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/Tools/ArmyCursorFeedback.cs", 100, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Validators/LegalityPreflights.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Validators/MilitaryAndSocietyValidator.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/MilitaryDiffVerifier.cs", 1000, true),
                ("src/HumankindArena.CliHost/Panels/AirProduction.cs", 970, false),
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.Compact.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tests/SR02MilTacticalTests.cs", 1000, false)
            };

            foreach (var (rel, maxLines, expectCrlf) in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    rel + " must not contain a UTF-8 BOM.");
                if (!expectCrlf)
                    Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF line endings.");
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} has {lines} lines (cap {maxLines}).");
                string stripped = StripCommentsAndStrings(raw);
                Assert(CountBraces(stripped) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(stripped, @"catch\s*\{\s*\}"), rel + " must not contain empty catch blocks.");
                Assert(!Regex.IsMatch(stripped, @"\?\?\s*0\b") && !Regex.IsMatch(stripped, @"\?\?\s*int\.MaxValue\b"),
                    rel + " must not contain ?? 0 or ?? int.MaxValue.");
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int turn, int frame, int width, int height) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, Turn = turn, SandboxFrame = frame,
            GameId = "sr02-mil-game", LoadId = "sr02-mil-load",
            BridgeVersion = ArenaRelease.Current,
            WorldWidth = width, WorldHeight = height, WorldWrap = true,
            NumberOfMajorEmpires = 4, IsAlive = true,
            KnownFameStandings = Enumerable.Range(0, 4).Select(i => new FameStandingDto
            {
                EmpireIndex = i, IsSelf = i == seat, IsAlive = true, EmpireName = $"Empire{i}", Rank = i + 1
            }).ToList()
        }
    };

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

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

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static int CountBraces(string code)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == '{') depth++;
            else if (c == '}') depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR02-MilTactical assertion failed: " + message);
    }
}
